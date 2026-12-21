using HarfBuzz.Gpu;

namespace HarfBuzz.Tests.Gpu;

/// <summary>
/// The encoders driven directly through their callbacks (shapes, random cubic/quadratic contours, paint
/// sequences with transforms, gradients, groups, path and rectangle clips), compared byte for byte with
/// native hb-gpu 15.2: <c>gpu-scenarios.txt</c> is the output of <c>scripts/gpu-oracle.cc --scenarios</c>.
/// </summary>
public sealed class GpuScenarioTests
{
    private static Dictionary<string, (int Length, ulong Hash)> Expected()
    {
        var d = new Dictionary<string, (int, ulong)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Gpu", "gpu-scenarios.txt")))
        {
            string[] f = line.Split(';');
            d[f[1]] = (int.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture),
                ulong.Parse(f[3], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
        }
        return d;
    }

    private static uint s_lcg;

    private static float Rnd(float lo, float hi)
    {
        s_lcg = unchecked((s_lcg * 1664525u) + 1013904223u);
        return lo + ((hi - lo) * (float)((s_lcg >> 8) & 0xFFFF) / 65535f);
    }

    private static ulong Hash(GpuBlob? blob, GlyphExtents ext)
    {
        ulong h = 0xcbf29ce484222325ul;
        void U32(uint v)
        {
            for (int i = 0; i < 4; i++)
            {
                h ^= (byte)(v >> (8 * i));
                h *= 0x100000001b3ul;
            }
        }
        U32(blob is null ? 0xFFFFFFFFu : (uint)blob.Length);
        U32((uint)ext.XBearing);
        U32((uint)ext.YBearing);
        U32((uint)ext.Width);
        U32((uint)ext.Height);
        if (blob is not null)
        {
            foreach (byte b in blob.Data)
            {
                h ^= b;
                h *= 0x100000001b3ul;
            }
        }
        return h;
    }

    private static readonly ColorStop[] s_stops =
    [
        new(0.75f, false, Color.FromBgra(255, 0, 0, 255)),
        new(0.25f, true, Color.FromBgra(0, 0, 0, 128)),
        new(0.5f, false, Color.FromBgra(0, 200, 100, 30)),
    ];

    [Fact]
    public void EncodingsMatchNative()
    {
        Dictionary<string, (int Length, ulong Hash)> expected = Expected();
        var got = new List<(string Name, int Length, ulong Hash)>();
        void Record(string name, GpuBlob? blob, GlyphExtents ext) => got.Add((name, blob?.Length ?? -1, Hash(blob, ext)));

        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        GpuBlob? b;
        GlyphExtents ext;

        draw.SetScale(1000, 1000);
        st.Line(10, 10, 4, 50, 30, 2, HbDrawState.LineCap.Butt);
        b = draw.Encode(out ext);
        Record("line", b, ext);
        st.Line(10, 10, 4, 50, 10, float.NaN, HbDrawState.LineCap.Square);
        b = draw.Encode(out ext);
        Record("line-square", b, ext);
        st.Rectangle(0, 0, 20, 10, float.NaN);
        b = draw.Encode(out ext);
        Record("rect", b, ext);
        st.Rectangle(0, 0, 20, 10, 2);
        b = draw.Encode(out ext);
        Record("rect-stroke", b, ext);
        st.Circle(50, 50, 25, float.NaN);
        b = draw.Encode(out ext);
        Record("circle", b, ext);
        st.Circle(50, 50, 25, 2);
        b = draw.Encode(out ext);
        Record("circle-stroke", b, ext);
        st.Circle(0.3f, -7.1f, 1234.5f, 3);
        b = draw.Encode(out ext);
        Record("circle-big", b, ext);

        s_lcg = 1;
        Span<float> v = stackalloc float[6];
        for (int i = 0; i < 300; i++)
        {
            float r = i < 100 ? 50f : i < 200 ? 1000f : 7000f;
            int segs = 1 + (i % 7);
            st.Reset();
            v[0] = Rnd(-r, r);
            v[1] = Rnd(-r, r);
            st.MoveTo(v[0], v[1]);
            for (int k = 0; k < segs; k++)
            {
                for (int j = 0; j < 6; j++)
                {
                    v[j] = Rnd(-r, r);
                }
                switch ((i + k) % 3)
                {
                    case 0:
                        st.CubicTo(v[0], v[1], v[2], v[3], v[4], v[5]);
                        break;
                    case 1:
                        st.QuadraticTo(v[0], v[1], v[2], v[3]);
                        break;
                    default:
                        st.LineTo(v[0], v[1]);
                        break;
                }
            }
            st.ClosePath();
            b = draw.Encode(out ext);
            Record($"random-{i}", b, ext);
            draw.RecycleBlob(b);
        }

        Font font = GpuDrawTests.Roboto();
        uint a = GpuDrawTests.Glyph(font, 'a'), bg = GpuDrawTests.Glyph(font, 'b');
        var p = new GpuPaint();
        var cl = new ColorLine(s_stops, PaintExtend.Reflect);
        p.SetScale(1000, 1000);

        p.PushGroup();
        p.PushTransform(0.8f, 0.3f, -0.2f, 1.1f, 15.5f, -20.25f);
        p.PushClipGlyph(a, font);
        p.Color(true, Color.FromBgra(10, 20, 30, 200));
        p.PushTransform(1.5f, 0, 0, 0.5f, 3, 4);
        p.LinearGradient(cl, 10, 20, 300, 40, 50, 400);
        p.RadialGradient(cl, 100, 100, 10, 200, 150, 300);
        p.SweepGradient(cl, 250, 250, 0.3f, 4.5f);
        p.PopTransform();
        p.PushClipGlyph(bg, font);
        p.PushGroup();
        p.Color(false, Color.FromBgra(200, 100, 50, 255));
        p.PopGroup(CompositeMode.Multiply);
        p.PopClip();
        p.PopClip();
        p.PopTransform();
        p.PopGroup(CompositeMode.Xor);
        b = p.Encode(out ext);
        Record("paint-mixed", b, ext);

        IGlyphOutlineSink? pdf = p.PushClipPathStart();
        Assert.NotNull(pdf);
        new HbDrawState(pdf).Circle(300, 300, 200, float.NaN);
        p.PushClipPathEnd();
        p.PushClipGlyph(a, font);
        p.Color(false, Color.FromBgra(1, 2, 3, 4));
        p.PopClip();
        p.LinearGradient(cl, 0, 0, 100, 0, 0, 100);
        p.PopClip();
        p.PushTransform(2, 0, 0, 2, 0, 0);
        p.PushClipRectangle(-50, -60, 70, 80);
        p.RadialGradient(cl, 0, 0, 5, 10, 10, 50);
        p.PopClip();
        p.PopTransform();
        b = p.Encode(out ext);
        Record("paint-paths", b, ext);

        p.SetCustomPaletteColor(0, Color.FromBgra(9, 9, 9, 9));
        p.PaintGlyph(font, a);
        b = p.Encode(out ext);
        Record("paint-glyph", b, ext);

        Assert.Equal(expected.Count, got.Count);
        var mismatches = got.Where(g => expected[g.Name] != (g.Length, g.Hash))
            .Select(g => $"{g.Name}: {g.Length};{g.Hash:x16} (expected {expected[g.Name].Length};{expected[g.Name].Hash:x16})").ToList();
        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches));
    }
}
