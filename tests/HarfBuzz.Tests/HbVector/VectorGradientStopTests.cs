using System.Globalization;
using System.Text.RegularExpressions;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>Port of HarfBuzz's <c>test/vector/test-vector-gradient.c</c>.</summary>
public sealed class VectorGradientStopTests
{
    private record struct Stop(float Offset, float R, float G, float B, float A)
    {
        public readonly float this[int k] => k switch { 0 => R, 1 => G, 2 => B, _ => A };
    }

    private static string Render(VectorFormat format, ColorStop[] stops, PaintExtend extend = PaintExtend.Pad)
    {
        VectorPaint paint = VectorTestUtil.Paint(format, new VectorExtents(0, 0, 100, 100));
        paint.PushClipRectangle(0, 0, 100, 100);
        paint.LinearGradient(new ColorLine(stops, extend), 0, 0, 100, 0, 0, 100);
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    private static List<Stop> ParseSvgStops(string doc)
    {
        var stops = new List<Stop>();
        var re = new Regex("<stop offset=\"([^\"]*)\" stop-color=\"rgb\\(([0-9]+),([0-9]+),([0-9]+)\\)\"([^>]*)>");
        foreach (Match m in re.Matches(doc))
        {
            float opacity = 1f;
            Match o = Regex.Match(m.Groups[5].Value, "stop-opacity=\"([^\"]*)\"");
            if (o.Success)
            {
                opacity = VectorTestUtil.ParseFloat(o.Groups[1].Value);
            }
            stops.Add(new Stop(VectorTestUtil.ParseFloat(m.Groups[1].Value),
                int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 255f,
                int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) / 255f,
                int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) / 255f, opacity));
        }
        return stops;
    }

    private static void ColorAt(List<Stop> stops, float t, bool premultiplied, Span<float> output)
    {
        int i = 0;
        while (i + 2 < stops.Count && stops[i + 1].Offset <= t)
        {
            i++;
        }
        Stop s0 = stops[i], s1 = stops[i + 1];
        float u = s1.Offset > s0.Offset ? (t - s0.Offset) / (s1.Offset - s0.Offset) : 0f;
        float a = s0.A + (u * (s1.A - s0.A));
        for (int k = 0; k < 3; k++)
        {
            output[k] = premultiplied
                ? (s0[k] * s0.A) + (u * ((s1[k] * s1.A) - (s0[k] * s0.A)))
                : (s0[k] + (u * (s1[k] - s0[k]))) * a;
        }
        output[3] = a;
    }

    private static int Check(ColorStop[] stops)
    {
        List<Stop> given = [.. stops.Select(s => new Stop(s.Offset, s.Color.Red / 255f, s.Color.Green / 255f, s.Color.Blue / 255f, s.Color.Alpha / 255f))];
        List<Stop> written = ParseSvgStops(Render(VectorFormat.Svg, stops));
        Assert.True(written.Count >= 2);
        Span<float> want = stackalloc float[4], got = stackalloc float[4];
        for (int i = 0; i < 1000; i++)
        {
            float t = (i + .5f) / 1000f;
            ColorAt(given, t, true, want);
            ColorAt(written, t, false, got);
            for (int k = 0; k < 4; k++)
            {
                Assert.True(MathF.Abs(want[k] - got[k]) < 4f / 255f);
            }
        }
        string pdf = Render(VectorFormat.Pdf, stops);
        int functions = VectorTestUtil.Count(pdf, "/FunctionType 2");
        bool translucent = stops.Any(s => s.Color.Alpha != 255);
        int pieces = 0;
        for (int i = 0; i + 1 < written.Count; i++)
        {
            if (written[i].Offset != written[i + 1].Offset)
            {
                pieces++;
            }
        }
        Assert.Equal(pieces * (translucent ? 2 : 1), functions);
        return written.Count;
    }

    private static ColorStop S(float offset, byte b, byte g, byte r, byte a) => new(offset, false, Color.FromBgra(b, g, r, a));

    [Fact]
    public void StopsComeToColr()
    {
        Assert.Equal(2, Check([S(0, 0, 0, 255, 255), S(1, 0, 0, 0, 0)]));
        Assert.Equal(4, Check([S(0, 0, 0, 255, 255), S(.5f, 0, 255, 0, 0), S(1, 255, 0, 0, 255)]));
        Assert.True(Check([S(0, 0, 165, 255, 255), S(1, 0, 0, 0, 77)]) > 2);
        Assert.True(Check([S(0, 255, 255, 255, 10), S(.3f, 0, 0, 0, 255), S(1, 0, 255, 0, 128)]) > 3);
        Assert.Equal(3, Check([S(0, 0, 0, 255, 128), S(.5f, 0, 255, 0, 128), S(1, 255, 0, 0, 128)]));
        Assert.Equal(2, Check([S(0, 0, 0, 255, 255), S(1, 255, 0, 0, 255)]));
    }

    private const int Directions = 3600;

    private static string RenderSweep(VectorFormat format, ColorStop[] stops, PaintExtend extend, float period, out byte[] raw)
    {
        VectorPaint paint = VectorTestUtil.Paint(format, new VectorExtents(-100, -100, 200, 200));
        paint.PushClipRectangle(-100, -100, 100, 100);
        paint.SweepGradient(new ColorLine(stops, extend), 0, 0, 0, period);
        paint.PopClip();
        raw = paint.Render()!;
        return VectorTestUtil.Doc(raw);
    }

    private static void MarkDirections(bool[] seen, float cx, float cy, ReadOnlySpan<float> xy, int n)
    {
        const double PerRadian = Directions / 2 / Math.PI;
        double first = 0, lo = 0, hi = 0;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            double dx = xy[2 * i] - cx, dy = xy[(2 * i) + 1] - cy;
            if ((dx * dx) + (dy * dy) < 1.0)
            {
                continue;
            }
            double a = Math.Atan2(dy, dx) * PerRadian;
            if (!found)
            {
                found = true;
                first = a;
                continue;
            }
            double d = a - first;
            while (d > Directions / 2)
            {
                d -= Directions;
            }
            while (d < -Directions / 2)
            {
                d += Directions;
            }
            lo = Math.Min(lo, d);
            hi = Math.Max(hi, d);
        }
        if (!found)
        {
            return;
        }
        long from = (long)Math.Ceiling(first + lo - 0.5 - 0.1);
        long to = (long)Math.Floor(first + hi - 0.5 + 0.1);
        for (long k = from; k <= to; k++)
        {
            seen[((k % Directions) + Directions) % Directions] = true;
        }
    }

    private static int SvgSweepDirections(string doc, bool[] seen)
    {
        int wedges = 0;
        var number = new Regex(@"-?[0-9]*\.?[0-9]+");
        for (int p = doc.IndexOf("<path d=\"M", StringComparison.Ordinal); p >= 0; p = doc.IndexOf("<path d=\"M", p + 1, StringComparison.Ordinal))
        {
            int start = p + "<path d=\"M".Length;
            int end = start;
            while (end < doc.Length && doc[end] != 'Z' && doc[end] != '"')
            {
                end++;
            }
            float[] xy = [.. number.Matches(doc[start..end]).Select(m => VectorTestUtil.ParseFloat(m.Value))];
            Assert.True(xy.Length >= 6 && xy.Length % 2 == 0 && xy.Length <= 16);
            MarkDirections(seen, xy[0], xy[1], xy.AsSpan(2), (xy.Length / 2) - 1);
            wedges++;
        }
        return wedges;
    }

    private static int PdfSweepDirections(string doc, byte[] raw, bool[] seen)
    {
        int shading = doc.IndexOf("/ShadingType 6 /ColorSpace /DeviceRGB", StringComparison.Ordinal);
        Assert.True(shading >= 0);
        int decode = doc.IndexOf("/Decode [", shading, StringComparison.Ordinal);
        float[] d = VectorTestUtil.Floats(doc, decode + "/Decode [".Length, 4);
        float[] lo = [d[0], d[2]], hi = [d[1], d[3]];
        int l = doc.IndexOf("/Length ", shading, StringComparison.Ordinal) + "/Length ".Length;
        int length = int.Parse(Regex.Match(doc[l..], "^[0-9]+").Value, CultureInfo.InvariantCulture);
        int p = doc.IndexOf("stream\n", shading, StringComparison.Ordinal) + "stream\n".Length;
        const int Patch = 1 + (12 * 4) + (4 * 3);
        Assert.Equal(0, length % Patch);
        Span<float> xy = stackalloc float[24];
        for (int i = 0; i < length / Patch; i++, p += Patch)
        {
            for (int k = 0; k < 24; k++)
            {
                xy[k] = lo[k & 1] + (((raw[p + 1 + (2 * k)] << 8) | raw[p + 2 + (2 * k)]) / 65535f * (hi[k & 1] - lo[k & 1]));
            }
            MarkDirections(seen, xy[0], xy[1], xy[6..], 4);
        }
        return length / Patch;
    }

    [Fact]
    public void SweepWedgesGoAllTheWayAround()
    {
        ColorStop[] stops = [S(0, 0, 0, 255, 255), S(1, 255, 0, 0, 64)];
        const float Degree = MathF.PI / 180f;
        foreach (VectorFormat format in new[] { VectorFormat.Svg, VectorFormat.Pdf })
        {
            foreach (PaintExtend extend in new[] { PaintExtend.Repeat, PaintExtend.Reflect })
            {
                string doc = RenderSweep(format, stops, extend, Degree, out byte[] raw);
                bool[] seen = new bool[Directions];
                int wedges = format == VectorFormat.Svg ? SvgSweepDirections(doc, seen) : PdfSweepDirections(doc, raw, seen);
                Assert.True(wedges >= 4 * 360);
                Assert.All(seen, Assert.True);
            }
        }
    }
}
