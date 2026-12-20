// Port of test/api/test-paint.c: the paint traces of results-paint/ (test_hb_paint, OpenType flavor, with paint
// funcs that set fill_glyph as upstream's do), test_push_clip_path_nil_returns_null, test_push_clip_path_round_trip
// (at the sink level: managed draw sinks get the calls as made, without hb_draw_*'s synthesized closing line) and
// test_fill_glyph_nil_decomposes. The FreeType flavor and the remaining helper tests are not ported here.
using System.Globalization;
using System.Text;

namespace HarfBuzz.Tests.Upstream;

public sealed class PaintTests
{
    /// <summary>C's <c>%.3g</c>.</summary>
    private static string G(float v)
    {
        string s = ((double)v).ToString("G3", CultureInfo.InvariantCulture);
        int e = s.IndexOf('E');
        if (e < 0)
        {
            return s;
        }
        string mantissa = s[..e], exp = s[(e + 1)..];
        char sign = exp[0] == '-' ? '-' : '+';
        string digits = exp.TrimStart('+', '-').TrimStart('0').PadLeft(2, '0');
        return $"{mantissa}e{sign}{digits}";
    }

    private static string Rgba(Color c) => $"{c.Red} {c.Green} {c.Blue} {c.Alpha}";

    /// <summary>The paint funcs of <c>get_test_paint_funcs</c> (fill_glyph set, push_group_for not).</summary>
    private class TestPaint : IPaintFuncs
    {
        private readonly StringBuilder _s = new();
        private int _level;

        public string Output => _s.ToString();

        public int Level => _level;

        protected void Print(string line) => _s.Append(' ', 2 * _level).Append(line).Append('\n');

        private static float Clean(float v) => v == 0f ? 0f : v;

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
        {
            Print($"start transform {G(Clean(xx))} {G(Clean(yx))} {G(Clean(xy))} {G(Clean(yy))} {G(Clean(dx))} {G(Clean(dy))}");
            _level++;
        }

        public void PopTransform()
        {
            _level--;
            Print("end transform");
        }

        public virtual void FillGlyph(uint glyph, Font font, bool isForeground, Color color) =>
            Print($"fill glyph {glyph} solid {Rgba(color)}");

        public bool ColorGlyph(uint glyph, Font font)
        {
            Print($"paint color glyph {glyph}; acting as failed");
            return false;
        }

        public void PushClipGlyph(uint glyph, Font font)
        {
            Print($"start clip glyph {glyph}");
            _level++;
        }

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
        {
            Print($"start clip rectangle {G(xMin)} {G(yMin)} {G(xMax)} {G(yMax)}");
            _level++;
        }

        public void PopClip()
        {
            _level--;
            Print("end clip");
        }

        public void Color(bool isForeground, Color color) => Print($"solid {Rgba(color)}");

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
        {
            GlyphExtents e = extents ?? default;
            Print($"image type {format} size {width} {height} slant {G(slant)} extents {e.XBearing} {e.YBearing} {e.Width} {e.Height}");
            return true;
        }

        private void ColorStops(PaintExtend extend, ReadOnlySpan<ColorStop> stops)
        {
            Print($"colors {(int)extend}");
            _level++;
            foreach (ColorStop s in stops)
            {
                Print($"{G(s.Offset)} {Rgba(s.Color)}");
            }
            _level--;
        }

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
            PaintHelpers.ReduceLinearAnchors(x0, y0, x1, y1, x2, y2, out float xx0, out float yy0, out float xx1, out float yy1);
            ColorStop[] stops = colorLine.Stops.ToArray();
            PaintHelpers.NormalizeColorLine(stops, out float min, out float max);
            float xxx0 = xx0 + (min * (xx1 - xx0)), yyy0 = yy0 + (min * (yy1 - yy0));
            float xxx1 = xx0 + (max * (xx1 - xx0)), yyy1 = yy0 + (max * (yy1 - yy0));
            Print("linear gradient");
            _level++;
            Print($"p0 {G(xxx0)} {G(yyy0)}");
            Print($"p1 {G(xxx1)} {G(yyy1)}");
            ColorStops(colorLine.Extend, stops);
            _level--;
        }

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
        {
            Print("radial gradient");
            _level++;
            Print($"p0 {G(x0)} {G(y0)} radius {G(r0)}");
            Print($"p1 {G(x1)} {G(y1)} radius {G(r1)}");
            ColorStops(colorLine.Extend, colorLine.Stops);
            _level--;
        }

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
        {
            Print("sweep gradient");
            _level++;
            Print($"center {G(x0)} {G(y0)}");
            Print($"angles {G(startAngle)} {G(endAngle)}");
            ColorStops(colorLine.Extend, colorLine.Stops);
            _level--;
        }

        public void PushGroup()
        {
            Print("push group");
            _level++;
        }

        public void PopGroup(CompositeMode mode)
        {
            _level--;
            Print($"pop group mode {(int)mode}");
        }

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    private const string NotoHand = "fonts/noto_handwriting-cff2_colr_1.otf";
    private const string TestGlyphs = "fonts/test_glyphs-glyf_colr_1.ttf";
    private const string TestGlyphsVf = "fonts/test_glyphs-glyf_colr_1_variable.ttf";
    private const string BadColrV1 = "fonts/bad_colrv1.ttf";
    private const string RocherAbc = "fonts/RocherColorGX.abc.ttf";

    public static TheoryData<string, float, uint, uint, string> PaintCases => new()
    {
        { NotoHand, 0f, 10, 0, "hand-10" },
        { NotoHand, 0.2f, 10, 0, "hand-10.2" },
        { TestGlyphs, 0, 6, 0, "test-6" },
        { TestGlyphs, 0, 10, 0, "test-10" },
        { TestGlyphs, 0, 92, 0, "test-92" },
        { TestGlyphs, 0, 106, 0, "test-106" },
        { TestGlyphs, 0, 116, 0, "test-116" },
        { TestGlyphs, 0, 123, 0, "test-123" },
        { TestGlyphs, 0, 154, 0, "test-154" },
        { TestGlyphs, 0, 165, 0, "test-165" },
        { TestGlyphs, 0, 175, 0, "test-175" },
        { TestGlyphsVf, 0, 6, 0, "testvf-6" },
        { TestGlyphsVf, 0, 10, 0, "testvf-10" },
        { TestGlyphsVf, 0, 92, 0, "testvf-92" },
        { TestGlyphsVf, 0, 106, 0, "testvf-106" },
        { TestGlyphsVf, 0, 116, 0, "testvf-116" },
        { TestGlyphsVf, 0, 123, 0, "testvf-123" },
        { TestGlyphsVf, 0, 154, 0, "testvf-154" },
        { TestGlyphsVf, 0, 165, 0, "testvf-165" },
        { TestGlyphsVf, 0, 175, 0, "testvf-175" },
        { BadColrV1, 0, 154, 0, "bad-154" },
        { RocherAbc, 0.3f, 1, 0, "rocher-1" },
        { RocherAbc, 0.3f, 2, 2, "rocher-2" },
        { RocherAbc, 0, 3, 200, "rocher-3" },
        { "fonts/cbdt-format19-index2.ttf", 0, 1, 0, "cbdt-format19-index2-a" },
        { "fonts/cbdt-format19-index2.ttf", 0, 2, 0, "cbdt-format19-index2-b" },
        { "fonts/cbdt-format19-index5.ttf", 0, 1, 0, "cbdt-format19-index5-a" },
        { "fonts/cbdt-format19-index5.ttf", 0, 2, 0, "cbdt-format19-index5-gap" },
        { "fonts/cbdt-format19-index5.ttf", 0, 3, 0, "cbdt-format19-index5-c" },
    };

    [Theory]
    [MemberData(nameof(PaintCases))]
    public void test_hb_paint_ot(string fontFile, float slant, uint glyph, uint palette, string output)
    {
        Font font = ApiFonts.Font(fontFile);
        font.SetSyntheticSlant(slant);
        var paint = new TestPaint();
        // Upstream paints with palette 0 whatever the case's palette says.
        _ = palette;
        font.PaintGlyph(glyph, ref paint, 0, HarfBuzz.Color.FromRgba(0, 0, 0, 255));
        string expected = File.ReadAllText(ApiFonts.PathOf(Path.Combine("results-paint", output))).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(expected, paint.Output);
    }

    [Fact]
    public void test_push_clip_path_nil_returns_null()
    {
        IPaintFuncs funcs = new TestPaint();
        Assert.Null(funcs.PushClipPathStart());
        funcs.PushClipPathEnd();
    }

    private sealed class ClipPathRecorder : TestPaint, IPaintFuncs, IGlyphOutlineSink
    {
        public int MoveToCalls, LineToCalls, ClosePathCalls, PopClipCalls;
        public float LastX, LastY;
        public bool StartCalled, EndCalled;

        public IGlyphOutlineSink? PushClipPathStart()
        {
            StartCalled = true;
            return this;
        }

        public void PushClipPathEnd() => EndCalled = true;

        void IPaintFuncs.PopClip() => PopClipCalls++;

        public void MoveTo(float x, float y)
        {
            MoveToCalls++;
            (LastX, LastY) = (x, y);
        }

        public void LineTo(float x, float y)
        {
            LineToCalls++;
            (LastX, LastY) = (x, y);
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
        }

        public void Close() => ClosePathCalls++;
    }

    [Fact]
    public void test_push_clip_path_round_trip()
    {
        var r = new ClipPathRecorder();
        IPaintFuncs funcs = r;
        IGlyphOutlineSink? df = funcs.PushClipPathStart();
        Assert.True(r.StartCalled);
        Assert.Same(r, df);
        df!.MoveTo(1, 2);
        df.LineTo(3, 4);
        df.LineTo(5, 6);
        df.Close();
        Assert.Equal(1, r.MoveToCalls);
        Assert.Equal(2, r.LineToCalls);
        Assert.Equal(1, r.ClosePathCalls);
        funcs.PushClipPathEnd();
        Assert.True(r.EndCalled);
        funcs.PopClip();
        Assert.Equal(1, r.PopClipCalls);
    }

    /// <summary>Paint funcs without fill_glyph: the default decomposes it.</summary>
    private sealed class NoFillGlyph : IPaintFuncs
    {
        private readonly StringBuilder _s = new();

        public int Level;

        public string Output => _s.ToString();

        private void Print(string line) => _s.Append(' ', 2 * Level).Append(line).Append('\n');

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
        {
        }

        public void PopTransform()
        {
        }

        public bool ColorGlyph(uint glyph, Font font) => false;

        public void PushClipGlyph(uint glyph, Font font)
        {
            Print($"start clip glyph {glyph}");
            Level++;
        }

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
        {
        }

        public void PopClip()
        {
            Level--;
            Print("end clip");
        }

        public void Color(bool isForeground, Color color) => Print($"solid {Rgba(color)}");

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
        }

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
        {
        }

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
        {
        }

        public void PushGroup()
        {
        }

        public void PopGroup(CompositeMode mode)
        {
        }

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    [Fact]
    public void test_fill_glyph_nil_decomposes()
    {
        var data = new NoFillGlyph();
        IPaintFuncs funcs = data;
        funcs.FillGlyph(42, new Font(HarfBuzz.Face.CreateBuilder()), false, HarfBuzz.Color.FromBgra(1, 2, 3, 4));
        Assert.Equal(0, data.Level);
        Assert.Equal("start clip glyph 42\n  solid 3 2 1 4\nend clip\n", data.Output);
    }
}
