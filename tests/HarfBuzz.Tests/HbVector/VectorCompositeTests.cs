using System.Text.RegularExpressions;
using HarfBuzz.Vector;
using M = HarfBuzz.CompositeMode;

namespace HarfBuzz.Tests.HbVector;

/// <summary>Port of HarfBuzz's <c>test/vector/test-vector-composite.c</c>.</summary>
public sealed class VectorCompositeTests
{
    private static readonly Color Red = Color.FromBgra(0, 0, 255, 255);
    private static readonly Color Blue = Color.FromBgra(255, 0, 0, 255);
    private static readonly Color Green = Color.FromBgra(0, 255, 0, 255);

    private const string SvgRed = "fill=\"#F00\"";
    private const string SvgBlue = "fill=\"#00F\"";
    private const string PdfRed = "\n1 0 0 rg\n";
    private const string PdfBlue = "\n0 0 1 rg\n";

    private delegate void Scene(VectorPaint paint, int arg);

    private static string RenderOn(VectorFormat format, Color background, Scene scene, int arg)
    {
        VectorPaint paint = VectorTestUtil.Paint(format, new VectorExtents(0, 0, 100, 100));
        paint.Background = background;
        scene(paint, arg);
        byte[]? blob = paint.Render();
        Assert.NotNull(blob);
        Assert.NotEmpty(blob);
        return VectorTestUtil.Doc(blob);
    }

    private static string Render(VectorFormat format, Scene scene, int arg) => RenderOn(format, Color.FromBgra(0, 0, 0, 0), scene, arg);

    private static string Render(VectorFormat format, Scene scene, M mode) => Render(format, scene, (int)mode);

    /// <summary>Non-overlapping occurrences, as the C test counts them.</summary>
    private static int Count(string doc, string text)
    {
        int n = 0;
        for (int p = doc.IndexOf(text, StringComparison.Ordinal); p >= 0; p = doc.IndexOf(text, p + text.Length, StringComparison.Ordinal))
        {
            n++;
        }
        return n;
    }

    private static void CheckSvg(string doc)
    {
        var stack = new Stack<string>();
        for (int p = doc.IndexOf('<'); p >= 0; p = doc.IndexOf('<', p))
        {
            int end = doc.IndexOf('>', p);
            Assert.True(end >= 0);
            if (doc[p + 1] == '/')
            {
                Assert.NotEmpty(stack);
                Assert.Equal(stack.Pop(), doc[(p + 2)..end]);
            }
            else if (doc[end - 1] != '/')
            {
                int n = doc.IndexOfAny([' ', '>'], p + 1) - (p + 1);
                stack.Push(doc.Substring(p + 1, n));
            }
            p = end + 1;
        }
        Assert.Empty(stack);
        foreach (string r in new[] { "url(#", "href=\"#" })
        {
            for (int p = doc.IndexOf(r, StringComparison.Ordinal); p >= 0; p = doc.IndexOf(r, p, StringComparison.Ordinal))
            {
                p += r.Length;
                int n = doc.IndexOfAny([')', '"'], p) - p;
                Assert.Contains($" id=\"{doc.Substring(p, n)}\"", doc, StringComparison.Ordinal);
            }
        }
    }

    private static void CheckPdf(string doc)
    {
        int nObjects = Count(doc, " 0 obj\n");
        Assert.True(nObjects >= 4);
        for (int p = doc.IndexOf(" 0 R", StringComparison.Ordinal); p >= 0; p = doc.IndexOf(" 0 R", p + 4, StringComparison.Ordinal))
        {
            int q = p;
            while (q > 0 && char.IsAsciiDigit(doc[q - 1]))
            {
                q--;
            }
            int id = int.Parse(doc.AsSpan(q, p - q), provider: System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(id, 1, nObjects);
        }
        for (int p = doc.IndexOf("\nstream\n", StringComparison.Ordinal); p >= 0; p = doc.IndexOf("\nstream\n", p, StringComparison.Ordinal))
        {
            p += 8;
            int end = doc.IndexOf("endstream", p, StringComparison.Ordinal);
            Assert.True(end >= 0);
            int depth = 0;
            while (p < end)
            {
                int eol = doc.IndexOf('\n', p);
                Assert.True(eol >= 0 && eol <= end);
                string line = doc[p..eol];
                if (line == "q")
                {
                    depth++;
                }
                else if (line == "Q")
                {
                    depth--;
                    Assert.True(depth >= 0);
                }
                else if (line.Length > 3 && (line.EndsWith(" Do", StringComparison.Ordinal) || line.EndsWith(" gs", StringComparison.Ordinal)))
                {
                    Assert.Equal('/', line[0]);
                    string def = line[..^3] + " ";
                    int found = doc.IndexOf(def, StringComparison.Ordinal);
                    Assert.True(found >= 0 && char.IsAsciiDigit(doc[found + def.Length]));
                }
                p = eol + 1;
            }
            Assert.Equal(0, depth);
        }
    }

    private static void Square(VectorPaint paint, float x, float y, Color color)
    {
        paint.PushClipRectangle(x, y, x + 50, y + 50);
        paint.Color(false, color);
        paint.PopClip();
    }

    private static void CompositeScene(VectorPaint paint, int mode)
    {
        paint.PushGroup();
        Square(paint, 10, 10, Blue);
        paint.PushGroup();
        Square(paint, 40, 40, Red);
        paint.PopGroup((M)mode);
        paint.PopGroup(M.SrcOver);
    }

    private static int IndexOf(string s, string t) => s.IndexOf(t, StringComparison.Ordinal);

    [Fact]
    public void ModesSvg()
    {
        for (M mode = M.Clear; mode <= M.Plus; mode++)
        {
            string doc = Render(VectorFormat.Svg, CompositeScene, mode);
            CheckSvg(doc);
            string body = doc[IndexOf(doc, "</defs>")..];
            int red = Count(doc, SvgRed), blue = Count(doc, SvgBlue);
            int bodyRed = Count(body, SvgRed), bodyBlue = Count(body, SvgBlue);
            int firstRed = IndexOf(body, SvgRed), firstBlue = IndexOf(body, SvgBlue);
            switch (mode)
            {
                case M.Clear:
                    Assert.True(red == 0 && blue == 0);
                    break;
                case M.Src:
                    Assert.True(red == 1 && blue == 0);
                    break;
                case M.Dest:
                    Assert.True(red == 0 && blue == 1);
                    break;
                case M.SrcOver:
                    Assert.True(bodyRed == 1 && bodyBlue == 1 && firstBlue < firstRed);
                    Assert.DoesNotContain("<mask", doc, StringComparison.Ordinal);
                    break;
                case M.DestOver:
                    Assert.True(bodyRed == 1 && bodyBlue == 1 && firstRed < firstBlue);
                    Assert.DoesNotContain("<mask", doc, StringComparison.Ordinal);
                    break;
                case M.SrcIn or M.SrcOut:
                    Assert.True(red == 1 && bodyRed == 1 && blue == 1 && bodyBlue == 0);
                    Assert.Equal(1, Count(body, " mask=\"url(#"));
                    break;
                case M.DestIn or M.DestOut:
                    Assert.True(blue == 1 && bodyBlue == 1 && red == 1 && bodyRed == 0);
                    Assert.Equal(1, Count(body, " mask=\"url(#"));
                    break;
                case M.SrcAtop or M.DestAtop or M.Xor:
                    Assert.True(red == 1 && blue == 1 && bodyRed == 0 && bodyBlue == 0);
                    Assert.True(Count(doc, "<use ") == 4 && Count(body, "<use ") == 2);
                    Assert.Equal(1, Count(body, "plus-lighter"));
                    Assert.Contains("isolation:isolate", body, StringComparison.Ordinal);
                    break;
                case M.Plus:
                    Assert.True(bodyRed == 1 && bodyBlue == 1 && firstBlue < firstRed);
                    Assert.Equal(1, Count(body, "plus-lighter"));
                    Assert.Contains("isolation:isolate", body, StringComparison.Ordinal);
                    break;
            }
            int white = Count(doc, "fill=\"#FFF\"/>\n<rect ");
            Assert.Equal(mode switch
            {
                M.SrcOut or M.DestOut or M.SrcAtop or M.DestAtop => 1,
                M.Xor => 2,
                _ => 0,
            }, white);
        }
    }

    private static void OpenScopesScene(VectorPaint paint, int mode)
    {
        Square(paint, 0, 0, Blue);
        paint.PushTransform(0.5f, 0, 0, 0.5f, 7, 9);
        paint.PushClipRectangle(0, 0, 90, 90);
        Square(paint, 20, 20, Blue);
        paint.PushGroup();
        Square(paint, 40, 40, Red);
        paint.PopGroup((M)mode);
        Square(paint, 30, 30, Red);
        paint.PopClip();
        paint.PopTransform();
    }

    [Fact]
    public void OpenScopesSvg()
    {
        const string Transform = "<g transform=\"matrix(0.5,0,0,0.5,7,9)\">";
        for (M mode = M.Clear; mode <= M.HslLuminosity; mode++)
        {
            string doc = Render(VectorFormat.Svg, OpenScopesScene, mode);
            CheckSvg(doc);
            string body = doc[IndexOf(doc, "</defs>")..];
            int lastTransform = body.LastIndexOf(Transform, StringComparison.Ordinal);
            int lastRed = body.LastIndexOf(SvgRed, StringComparison.Ordinal);
            Assert.True(lastTransform >= 0 && lastRed >= 0 && lastTransform < lastRed);
            switch (mode)
            {
                case M.Clear:
                    Assert.True(Count(doc, SvgBlue) == 0 && Count(doc, SvgRed) == 1);
                    Assert.Equal(1, Count(doc, Transform));
                    break;
                case M.Src:
                    Assert.True(Count(doc, SvgBlue) == 0 && Count(doc, SvgRed) == 2);
                    break;
                case M.Dest or M.SrcOver:
                    Assert.Equal(1, Count(doc, Transform));
                    break;
                case M.SrcIn:
                    Assert.True(Count(doc, SvgBlue) == 2 && Count(body, SvgBlue) == 0);
                    Assert.True(Count(doc, Transform) == 3 && Count(body, Transform) == 2);
                    break;
                case M.Multiply:
                    Assert.Equal(3, Count(body, Transform));
                    break;
                default:
                    break;
            }
        }
    }

    private static void RootScene(VectorPaint paint, int mode)
    {
        Square(paint, 10, 10, Blue);
        paint.PushGroup();
        Square(paint, 40, 40, Red);
        paint.PopGroup((M)mode);
    }

    private static readonly (M Mode, bool Isolated)[] RootTests =
    [
        (M.SrcOver, false), (M.SrcIn, false), (M.DestOut, false), (M.Xor, true), (M.Plus, true), (M.Multiply, true),
    ];

    [Fact]
    public void RootSvg()
    {
        foreach ((M mode, bool isolated) in RootTests)
        {
            string doc = Render(VectorFormat.Svg, RootScene, mode);
            CheckSvg(doc);
            Assert.Equal(isolated, doc.Contains("<g transform=\"scale(1,-1)\" style=\"isolation:isolate\">", StringComparison.Ordinal));
        }
    }

    private static void UnboundedScene(VectorPaint paint, int mode)
    {
        Square(paint, 10, 10, Blue);
        paint.PushGroup();
        paint.Color(false, Red);
        paint.PopGroup((M)mode);
    }

    private const float Far = 40000f;

    private static void FarSquare(VectorPaint paint, float x, Color color)
    {
        paint.PushTransform(1, 0, 0, 1, x, 0);
        paint.PushClipRectangle(0, 0, 10, 10);
        paint.Color(false, color);
        paint.PopClip();
        paint.PopTransform();
    }

    private static void FarScene(VectorPaint paint, int mode)
    {
        FarSquare(paint, Far, Blue);
        paint.PushGroup();
        FarSquare(paint, Far + 5, Red);
        paint.PopGroup((M)mode);
    }

    private static void FarGroupScene(VectorPaint paint, int mode)
    {
        paint.PushTransform(2, 0, 0, 2, 0, 0);
        paint.PushGroup();
        FarScene(paint, mode);
        paint.PopGroup(M.SrcOver);
        paint.PopTransform();
    }

    private static void FarOpenScene(VectorPaint paint, int mode)
    {
        paint.PushTransform(2, 0, 0, 2, 0, 0);
        FarScene(paint, mode);
        paint.PopTransform();
    }

    private static void CheckMaskRects(string doc, string which, float scale)
    {
        int end = IndexOf(doc, "</defs>");
        Assert.True(end >= 0);
        int n = 0;
        for (int p = IndexOf(doc, "<rect x=\""); p >= 0 && p < end; p = doc.IndexOf("<rect x=\"", p + 1, StringComparison.Ordinal))
        {
            int eol = doc.IndexOf('\n', p);
            Assert.True(eol >= 0 && eol <= end);
            string line = doc[p..eol];
            if (!line.Contains(" fill=\"#FFF\"", StringComparison.Ordinal) && !line.Contains(" mask=\"url(#", StringComparison.Ordinal))
            {
                continue;
            }
            float[] r = VectorTestUtil.Floats(line, 0, 4, "\" =ywidthegh");
            float x = r[0], y = r[1], width = r[2], height = r[3];
            Assert.True(n < which.Length);
            float left = scale * (which[n] == 's' ? Far + 5 : Far);
            float size = scale * 10;
            Assert.True(x < left && left + size < x + width);
            Assert.True(y < 0 && size < y + height);
            Assert.True(left - (2 * size) < x && x + width < left + (3 * size));
            n++;
        }
        Assert.Equal(which.Length, n);
    }

    [Fact]
    public void MaskBoundsSvg()
    {
        (M Mode, string Which)[] tests =
        [
            (M.SrcIn, "s"), (M.SrcOut, "ss"), (M.DestIn, "b"), (M.DestOut, "bb"), (M.SrcAtop, "bbs"), (M.DestAtop, "ssb"), (M.Xor, "bbss"),
        ];
        foreach ((M mode, string which) in tests)
        {
            string doc = Render(VectorFormat.Svg, FarScene, mode);
            CheckSvg(doc);
            CheckMaskRects(doc, which, 1);
            doc = Render(VectorFormat.Svg, FarGroupScene, mode);
            CheckSvg(doc);
            CheckMaskRects(doc, which, 1);
            doc = Render(VectorFormat.Svg, FarOpenScene, mode);
            CheckSvg(doc);
            CheckMaskRects(doc, which, 2);
        }
        string d = Render(VectorFormat.Svg, UnboundedScene, M.SrcIn);
        CheckSvg(d);
        Assert.Contains("<rect x=\"-32767\" y=\"-32767\" width=\"65534\" height=\"65534\" fill=\"#FFF\" mask=\"url(#", d, StringComparison.Ordinal);
    }

    private static void UnbalancedScene(VectorPaint paint, int mode)
    {
        paint.PushGroup();
        Square(paint, 10, 10, Blue);
        paint.PushGroup();
        paint.PushTransform(2, 0, 0, 2, 0, 0);
        paint.PushClipRectangle(0, 0, 40, 40);
        paint.Color(false, Red);
        paint.PopGroup((M)mode);
        paint.PopClip();
        paint.PopTransform();
        paint.PopGroup(M.SrcOver);
        paint.PopGroup((M)mode);
        paint.PopClip();
        Square(paint, 60, 60, Blue);
    }

    [Fact]
    public void UnbalancedSvgAndPdf()
    {
        for (M mode = M.Clear; mode <= M.Plus; mode++)
        {
            CheckSvg(Render(VectorFormat.Svg, UnbalancedScene, mode));
            CheckPdf(Render(VectorFormat.Pdf, UnbalancedScene, mode));
        }
    }

    private const int Nesting = 12;

    private static void NestedScene(VectorPaint paint, int arg)
    {
        paint.PushGroup();
        paint.PushClipRectangle(0, 0, 100, 100);
        for (int i = 0; i < arg; i++)
        {
            paint.Color(false, Blue);
        }
        paint.PopClip();
        for (int level = 0; level < Nesting; level++)
        {
            paint.PushGroup();
            paint.PushClipRectangle(0, 0, 100, 100);
            for (int i = 0; i < arg; i++)
            {
                paint.Color(false, Red);
            }
            paint.PopClip();
            paint.PopGroup(M.SrcAtop);
        }
        paint.PopGroup(M.SrcOver);
    }

    [Fact]
    public void NestedSvg()
    {
        string doc = Render(VectorFormat.Svg, NestedScene, 1);
        CheckSvg(doc);
        Assert.Equal(4 * Nesting, Count(doc, "<use "));

        doc = Render(VectorFormat.Svg, NestedScene, 12000);
        CheckSvg(doc);
        int uses = Count(doc, "<use ");
        Assert.True(uses != 0 && uses < 4 * Nesting && uses % 4 == 0);
        Assert.Equal(12000 * Nesting, Count(doc, SvgRed));
    }

    [Theory]
    [InlineData(VectorFormat.Svg)]
    [InlineData(VectorFormat.Pdf)]
    public void Reuse(VectorFormat format)
    {
        VectorPaint paint = VectorPaint.CreateOrFail(format)!;
        var blobs = new byte[2][];
        for (int i = 0; i < 2; i++)
        {
            paint.SetExtents(new VectorExtents(0, 0, 100, 100));
            CompositeScene(paint, (int)M.Xor);
            OpenScopesScene(paint, (int)M.SrcOut);
            blobs[i] = paint.Render()!;
            Assert.NotNull(blobs[i]);
        }
        Assert.Equal(blobs[0], blobs[1]);
    }

    private static void CompositeScenePdf(VectorPaint paint, int mode)
    {
        Square(paint, 0, 0, Green);
        CompositeScene(paint, mode);
    }

    [Fact]
    public void ModesPdf()
    {
        for (M mode = M.Clear; mode <= M.Plus; mode++)
        {
            string doc = Render(VectorFormat.Pdf, CompositeScenePdf, mode);
            CheckPdf(doc);
            int red = Count(doc, PdfRed), blue = Count(doc, PdfBlue);
            int masks = Count(doc, "/SMask"), inverted = Count(doc, "/S /Luminosity"), screen = Count(doc, "/BM /Screen");
            switch (mode)
            {
                case M.Clear:
                    Assert.True(red == 0 && blue == 0 && masks == 0 && screen == 0);
                    break;
                case M.Src:
                    Assert.True(red == 1 && blue == 0 && masks == 0 && screen == 0);
                    break;
                case M.Dest:
                    Assert.True(red == 0 && blue == 1 && masks == 0 && screen == 0);
                    break;
                case M.SrcOver or M.DestOver:
                    Assert.True(red == 1 && blue == 1 && masks == 0 && screen == 0);
                    break;
                case M.SrcIn or M.DestIn or M.SrcAtop or M.DestAtop:
                    Assert.True(red == 1 && blue == 1 && masks == 1 && inverted == 0 && screen == 0);
                    break;
                case M.SrcOut or M.DestOut:
                    Assert.True(red == 1 && blue == 1 && masks == 2 && inverted == 1 && screen == 0);
                    break;
                case M.Xor:
                    Assert.True(red == 1 && blue == 1 && masks == 4 && inverted == 2 && screen == 1);
                    break;
                case M.Plus:
                    Assert.True(red == 1 && blue == 1 && masks == 0 && screen == 1);
                    break;
            }
            string outer = doc[doc.LastIndexOf("\nstream\n", StringComparison.Ordinal)..];
            int painted = Count(outer, " Do\n");
            switch (mode)
            {
                case M.SrcIn or M.SrcOut or M.DestIn or M.DestOut or M.Src:
                    Assert.Equal(1, painted);
                    break;
                case M.DestOver or M.SrcAtop or M.DestAtop or M.Xor:
                    Assert.Equal(2, painted);
                    break;
                default:
                    break;
            }
        }
    }

    [Fact]
    public void OpenScopesPdf()
    {
        const string Transform = "\n0.5 0 0 0.5 7 9 cm\n";
        for (M mode = M.Clear; mode <= M.HslLuminosity; mode++)
        {
            string doc = Render(VectorFormat.Pdf, OpenScopesScene, mode);
            CheckPdf(doc);
            switch (mode)
            {
                case M.Clear:
                    Assert.True(Count(doc, PdfBlue) == 0 && Count(doc, PdfRed) == 1);
                    Assert.Equal(1, Count(doc, Transform));
                    break;
                case M.SrcIn:
                    Assert.True(Count(doc, PdfBlue) == 2 && Count(doc, PdfRed) == 2);
                    Assert.Equal(3, Count(doc, Transform));
                    break;
                case M.SrcOver or M.Multiply:
                    Assert.Equal(1, Count(doc, Transform));
                    break;
                default:
                    break;
            }
        }
    }

    [Fact]
    public void RootPdf()
    {
        foreach ((M mode, bool isolated) in RootTests)
        {
            string doc = Render(VectorFormat.Pdf, RootScene, mode);
            CheckPdf(doc);
            int page = IndexOf(doc, "\nstream\n") + 8;
            Assert.Equal(isolated, string.CompareOrdinal(doc, page, "q\n/Fm", 0, 5) == 0);
            if (isolated)
            {
                int end = doc.IndexOf("endstream", page, StringComparison.Ordinal);
                string content = doc[page..end];
                Assert.True(Count(content, " Do\n") >= 1);
                Assert.Equal(end, doc.IndexOf(" Do\nQ\n", page, StringComparison.Ordinal) + 6);
            }
        }
    }

    private static void CheckFormBoxes(string doc, string which)
    {
        int n = 0;
        for (int p = IndexOf(doc, "/BBox ["); p >= 0; p = doc.IndexOf("/BBox [", p + 1, StringComparison.Ordinal))
        {
            float[] b = VectorTestUtil.Floats(doc, p + "/BBox [".Length, 4);
            float x0 = b[0], y0 = b[1], x1 = b[2], y1 = b[3];
            Assert.True(n < which.Length);
            char c = which[n];
            float scale = 1;
            if (char.IsAsciiLetterUpper(c))
            {
                scale = 2;
                c = char.ToLowerInvariant(c);
            }
            float left = scale * (c == 's' ? Far + 5 : Far);
            float width = scale * (c == 'u' ? 15 : 10);
            Assert.True((int)x0 == -32767 && (int)y0 == -32767 && (int)y1 == 32767);
            Assert.True(left + width < x1 && x1 < left + (3 * width));
            int stream = doc.IndexOf("\nstream\n", p, StringComparison.Ordinal);
            Assert.True(stream >= 0);
            stream += 8;
            if (string.CompareOrdinal(doc, stream, "1 g\n", 0, 4) == 0)
            {
                Match m = Regex.Match(doc[stream..], @"^1 g\n(\S+) (\S+) (\S+) (\S+) re f\n/GS");
                Assert.True(m.Success);
                float x = VectorTestUtil.ParseFloat(m.Groups[1].Value), y = VectorTestUtil.ParseFloat(m.Groups[2].Value);
                float w = VectorTestUtil.ParseFloat(m.Groups[3].Value), h = VectorTestUtil.ParseFloat(m.Groups[4].Value);
                Assert.True(x <= x0 && y <= y0 && x + w >= x1 && y + h >= y1);
                int gs = doc.IndexOf(" gs\n0 g\n", stream, StringComparison.Ordinal);
                Assert.True(gs >= 0);
                m = Regex.Match(doc[gs..], @"^ gs\n0 g\n(\S+) (\S+) (\S+) (\S+) re f\n");
                Assert.True(m.Success);
                x = VectorTestUtil.ParseFloat(m.Groups[1].Value);
                y = VectorTestUtil.ParseFloat(m.Groups[2].Value);
                w = VectorTestUtil.ParseFloat(m.Groups[3].Value);
                h = VectorTestUtil.ParseFloat(m.Groups[4].Value);
                Assert.True(x <= x0 && y <= y0 && x + w >= x1 && y + h >= y1);
            }
            n++;
        }
        Assert.Equal(which.Length, n);
    }

    [Fact]
    public void FormBoundsPdf()
    {
        (M Mode, string Root, string Group, string Open)[] tests =
        [
            (M.SrcOver, "s", "su", "s"),
            (M.DestOver, "sb", "sbu", "sSB"),
            (M.SrcIn, "sb", "sbu", "sSB"),
            (M.DestIn, "sb", "sbu", "sSB"),
            (M.SrcAtop, "sb", "sbu", "sSB"),
            (M.DestAtop, "sb", "sbu", "sSB"),
            (M.SrcOut, "sbs", "sbsu", "sSBS"),
            (M.DestOut, "sbb", "sbbu", "sSBB"),
            (M.Xor, "sbbsu", "sbbsu", "sSBBSU"),
            (M.Multiply, "su", "su", "sU"),
        ];
        foreach ((M mode, string root, string group, string open) in tests)
        {
            string doc = Render(VectorFormat.Pdf, FarScene, mode);
            CheckPdf(doc);
            CheckFormBoxes(doc, root);
            doc = Render(VectorFormat.Pdf, FarGroupScene, mode);
            CheckPdf(doc);
            CheckFormBoxes(doc, group);
            doc = Render(VectorFormat.Pdf, FarOpenScene, mode);
            CheckPdf(doc);
            CheckFormBoxes(doc, open);
        }
        string d = Render(VectorFormat.Pdf, UnboundedScene, M.SrcOut);
        CheckPdf(d);
        Assert.Equal(3, Count(d, "/BBox ["));
        Assert.Equal(3, Count(d, "/BBox [-32767 -32767 32767 32767]\n"));
        Assert.Contains("\nstream\n1 g\n-32767 -32767 65534 65534 re f\n/GS", d, StringComparison.Ordinal);
    }

    private static void EmptyScene(VectorPaint paint, int arg)
    {
    }

    [Fact]
    public void BackgroundOnly()
    {
        foreach (Scene scene in new Scene[] { RootScene, EmptyScene })
        {
            string doc = Render(VectorFormat.Pdf, scene, M.Clear);
            CheckPdf(doc);
            Assert.Equal(1, Count(doc, "<< /Length 0 >>\nstream\nendstream"));
            Assert.True(Count(doc, PdfRed) == 0 && Count(doc, PdfBlue) == 0);

            doc = RenderOn(VectorFormat.Pdf, Green, scene, (int)M.Clear);
            CheckPdf(doc);
            Assert.Equal(1, Count(doc, "stream\n0 1 0 rg\n0 0 100 100 re f\nendstream"));
            Assert.True(Count(doc, PdfRed) == 0 && Count(doc, PdfBlue) == 0);

            doc = RenderOn(VectorFormat.Pdf, Color.FromBgra(0, 255, 0, 128), scene, (int)M.Clear);
            CheckPdf(doc);
            Assert.Equal(1, Count(doc, "stream\nq\n/GS0 gs\n0 1 0 rg\n0 0 100 100 re f\nQ\nendstream"));
            Assert.Equal(1, Count(doc, "/ca 0.502 "));

            doc = RenderOn(VectorFormat.Svg, Green, scene, (int)M.Clear);
            CheckSvg(doc);
            Assert.Equal(1, Count(doc, "<rect x=\"0\" y=\"-100\" width=\"100\" height=\"100\" fill=\"rgb(0,255,0)\"/>"));
            Assert.True(Count(doc, SvgRed) == 0 && Count(doc, SvgBlue) == 0);
        }
    }

    [Fact]
    public void NestedPdf()
    {
        string doc = Render(VectorFormat.Pdf, NestedScene, 1);
        CheckPdf(doc);
        Assert.Equal(Nesting, Count(doc, "/SMask"));

        doc = Render(VectorFormat.Pdf, NestedScene, 12000);
        CheckPdf(doc);
        int masks = Count(doc, "/SMask");
        Assert.True(masks != 0 && masks < Nesting);
        Assert.Equal(12000 * Nesting, Count(doc, PdfRed));
    }
}
