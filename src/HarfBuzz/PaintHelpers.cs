// Port of the color-line helpers of hb-paint.hh / hb-paint.cc that the raster and vector paint
// backends share: hb_color_lerp, hb_color_stops_sort, hb_paint_color_line_give_length,
// hb_paint_normalize_color_line, hb_paint_reduce_linear_anchors, hb_paint_premultiply_color_stops,
// hb_paint_premultiply_sweep_color_stops, hb_color_stops_cut, hb_paint_radial_gradient_circles and
// hb_paint_sweep_gradient_tiles.
namespace HarfBuzz;

/// <summary>A growable list of color stops (<c>hb_vector_t&lt;hb_color_stop_t&gt;</c>), reused across paints.</summary>
internal sealed class ColorStopList
{
    private ColorStop[] _items = new ColorStop[16];

    public int Count { get; private set; }

    public Span<ColorStop> Span => _items.AsSpan(0, Count);

    public ref ColorStop this[int i] => ref _items[i];

    public void Clear() => Count = 0;

    /// <summary><c>resize</c>: new items are default.</summary>
    public void Resize(int count)
    {
        if (count > _items.Length)
        {
            Array.Resize(ref _items, Math.Max(count, _items.Length * 2));
        }
        if (count > Count)
        {
            _items.AsSpan(Count, count - Count).Clear();
        }
        Count = count;
    }

    public void Shrink(int count)
    {
        if (count < Count)
        {
            Count = count;
        }
    }

    public void Add(in ColorStop stop)
    {
        if (Count == _items.Length)
        {
            Array.Resize(ref _items, _items.Length * 2);
        }
        _items[Count++] = stop;
    }

    public void CopyFrom(ReadOnlySpan<ColorStop> stops)
    {
        Resize(stops.Length);
        stops.CopyTo(_items);
    }

    public void Swap(ColorStopList other)
    {
        (_items, other._items) = (other._items, _items);
        (Count, other.Count) = (other.Count, Count);
    }
}

/// <summary>The color-line helpers of hb-paint (see the file header).</summary>
internal static class PaintHelpers
{
    /// <summary><c>HB_PAINT_MAX_SWEEP_TILES</c>.</summary>
    public const int MaxSweepTiles = 4096;

    private static uint Ch(uint c, int shift) => (c >> shift) & 0xFF;

    private static Color Rgba(uint b, uint g, uint r, uint a) => new((b << 24) | (g << 16) | (r << 8) | a);

    /// <summary><c>hb_color_lerp</c>: component-wise in byte space, rounded.</summary>
    public static Color Lerp(Color c0, Color c1, float t)
    {
        uint L(int shift)
        {
            uint v0 = Ch(c0.Value, shift), v1 = Ch(c1.Value, shift);
            float v = v0 + (t * ((float)v1 - (float)v0)) + 0.5f;
            if (!(v > 0f))
            {
                return 0;
            }
            if (v > 255f)
            {
                return 255;
            }
            return (uint)v;
        }
        return Rgba(L(24), L(16), L(8), L(0));
    }

    /// <summary><c>hb_color_lerp_premultiplied</c> (hb-paint.cc).</summary>
    public static Color LerpPremultiplied(Color c0, Color c1, float t)
    {
        float a0 = c0.Alpha, a1 = c1.Alpha;
        if (a0 == a1)
        {
            return Lerp(c0, c1, t);
        }
        float w0 = (1f - t) * a0, w1 = t * a1;
        float a = w0 + w1;
        if (!(a > 0f))
        {
            return new Color((a0 > a1 ? c0.Value : c1.Value) & ~0xFFu);
        }
        uint C(int shift)
        {
            float v = (((w0 * Ch(c0.Value, shift)) + (w1 * Ch(c1.Value, shift))) / a) + 0.5f;
            if (!(v > 0f))
            {
                return 0;
            }
            if (v > 255f)
            {
                return 255;
            }
            return (uint)v;
        }
        return Rgba(C(24), C(16), C(8), a < 255f ? (uint)(a + 0.5f) : 255);
    }

    /// <summary><c>hb_color_stops_sort</c>: a stable bottom-up merge sort by offset.</summary>
    public static void Sort(Span<ColorStop> stops)
    {
        int len = stops.Length;
        bool sorted = true;
        for (int i = 1; i < len && sorted; i++)
        {
            sorted = !(stops[i].Offset < stops[i - 1].Offset);
        }
        if (sorted)
        {
            return;
        }
        ColorStop[] scratch = System.Buffers.ArrayPool<ColorStop>.Shared.Rent(len);
        try
        {
            Span<ColorStop> from = stops, to = scratch.AsSpan(0, len);
            bool inStops = true;
            for (int width = 1; width < len; width *= 2)
            {
                for (int lo = 0; lo < len; lo += 2 * width)
                {
                    int mid = Math.Min(lo + width, len);
                    int hi = Math.Min(mid + width, len);
                    int i = lo, j = mid, k = lo;
                    while (i < mid && j < hi)
                    {
                        to[k++] = from[j].Offset < from[i].Offset ? from[j++] : from[i++];
                    }
                    while (i < mid)
                    {
                        to[k++] = from[i++];
                    }
                    while (j < hi)
                    {
                        to[k++] = from[j++];
                    }
                }
                Span<ColorStop> tmp = from;
                from = to;
                to = tmp;
                inStops = !inStops;
            }
            if (!inStops)
            {
                from.CopyTo(stops);
            }
        }
        finally
        {
            System.Buffers.ArrayPool<ColorStop>.Shared.Return(scratch);
        }
    }

    private static bool ShareOffset(ReadOnlySpan<ColorStop> stops)
    {
        for (int i = 1; i < stops.Length; i++)
        {
            if (stops[i].Offset != stops[0].Offset)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// <c>hb_paint_color_line_give_length</c> (vector form): a color line whose stops all share one
    /// offset is given a length of 1 around it if it pads; false if nothing is to be painted.
    /// </summary>
    public static bool GiveLength(ColorStopList stops, PaintExtend extend)
    {
        int count = stops.Count;
        if (!ShareOffset(stops.Span))
        {
            return true;
        }
        if (count == 0 || extend != PaintExtend.Pad)
        {
            return false;
        }
        stops.Resize(Math.Max(count, 4));
        ColorStop first = stops[0], last = stops[count - 1];
        float offset = first.Offset;
        int n = 0;
        stops[n++] = first with { Offset = offset - 0.5f };
        if (count > 1)
        {
            stops[n++] = first with { Offset = offset };
            stops[n++] = last with { Offset = offset };
        }
        stops[n++] = last with { Offset = offset + 0.5f };
        stops.Shrink(n);
        return true;
    }

    /// <summary><c>hb_paint_normalize_color_line</c>: sorts the stops and rescales them to [0, 1].</summary>
    public static void NormalizeColorLine(Span<ColorStop> stops, out float min, out float max)
    {
        if (stops.Length == 0)
        {
            min = max = 0f;
            return;
        }
        Sort(stops);
        float mn = stops[0].Offset, mx = stops[0].Offset;
        for (int i = 1; i < stops.Length; i++)
        {
            mn = HbFloat.Min(mn, stops[i].Offset);
            mx = HbFloat.Max(mx, stops[i].Offset);
        }
        if (mn != mx)
        {
            for (int i = 0; i < stops.Length; i++)
            {
                stops[i] = stops[i] with { Offset = (stops[i].Offset - mn) / (mx - mn) };
            }
        }
        min = mn;
        max = mx;
    }

    /// <summary><c>hb_paint_reduce_linear_anchors</c>: COLR's three anchors to a two-point axis.</summary>
    public static void ReduceLinearAnchors(float x0, float y0, float x1, float y1, float x2, float y2,
        out float xx0, out float yy0, out float xx1, out float yy1)
    {
        float q2x = x2 - x0, q2y = y2 - y0;
        float s = (q2x * q2x) + (q2y * q2y);
        if (s < 1e-6f)
        {
            xx0 = x0;
            yy0 = y0;
            xx1 = x1;
            yy1 = y1;
            return;
        }
        float q1x = x1 - x0, q1y = y1 - y0;
        if (q1x * q2y == q1y * q2x)
        {
            xx0 = xx1 = x0;
            yy0 = yy1 = y0;
            return;
        }
        float k = ((q2x * q1x) + (q2y * q1y)) / s;
        xx0 = x0;
        yy0 = y0;
        xx1 = x1 - (k * q2x);
        yy1 = y1 - (k * q2y);
    }

    private static Color WithAlpha(Color c, uint a) => Rgba(c.Blue, c.Green, c.Red, a);

    /// <summary>
    /// <c>hb_paint_premultiply_color_stops</c>: rewrites sorted stops into <paramref name="output"/> so that
    /// interpolating them unpremultiplied gives COLR's premultiplied interpolation; false to use them as they are.
    /// </summary>
    public static bool PremultiplyColorStops(ReadOnlySpan<ColorStop> stops, ColorStopList output, int maxSegments = 16)
    {
        int count = stops.Length;
        bool differ = false;
        for (int i = 1; i < count && !differ; i++)
        {
            differ = stops[i].Color.Alpha != stops[0].Color.Alpha;
        }
        if (!differ)
        {
            return false;
        }
        if (count > 256)
        {
            maxSegments = 1;
        }
        for (int i = 0; i < count; i++)
        {
            ColorStop s = stops[i];
            uint a = s.Color.Alpha;
            bool hasNext = i + 1 < count;
            ColorStop next = hasNext ? stops[i + 1] : default;
            uint nextA = hasNext ? next.Color.Alpha : 0u;

            if (a == 0)
            {
                uint prevA = i > 0 ? stops[i - 1].Color.Alpha : 0u;
                if (prevA != 0)
                {
                    output.Add(s with { Color = WithAlpha(stops[i - 1].Color, 0) });
                }
                if (nextA != 0)
                {
                    output.Add(s with { Color = WithAlpha(next.Color, 0) });
                }
                if (prevA == 0 && nextA == 0)
                {
                    output.Add(s);
                }
                continue;
            }

            output.Add(s);
            if (nextA == 0 || nextA == a || !(next.Offset > s.Offset))
            {
                continue;
            }
            uint dc = 0;
            for (int shift = 8; shift <= 24; shift += 8)
            {
                int d = (int)Ch(s.Color.Value, shift) - (int)Ch(next.Color.Value, shift);
                dc = Math.Max(dc, (uint)(d < 0 ? -d : d));
            }
            uint da = a > nextA ? a - nextA : nextA - a;
            uint segments = Math.Min((uint)maxSegments, ((dc * da) + 2039) / 2040);
            for (uint k = 1; k < segments; k++)
            {
                float u = (float)k / segments;
                float alpha = a + (u * ((float)nextA - (float)a));
                uint C(int shift)
                {
                    float c0 = (float)Ch(s.Color.Value, shift) * a;
                    float c1 = (float)Ch(next.Color.Value, shift) * nextA;
                    return (uint)HbFloat.Clamp(((c0 + (u * (c1 - c0))) / alpha) + .5f, 0f, 255f);
                }
                output.Add(new ColorStop(s.Offset + (u * (next.Offset - s.Offset)), false,
                    Rgba(C(24), C(16), C(8), (uint)(alpha + .5f))));
            }
        }
        return true;
    }

    /// <summary><c>hb_paint_premultiply_sweep_color_stops</c>.</summary>
    public static bool PremultiplySweepColorStops(ReadOnlySpan<ColorStop> stops, PaintExtend extend, float span, ColorStopList output)
    {
        uint maxCount = uint.MaxValue;
        if (extend is PaintExtend.Repeat or PaintExtend.Reflect)
        {
            float periods = MathF.Floor(HbFloat.TwoPi / MathF.Abs(span)) + 2f;
            if (!(periods <= MaxSweepTiles))
            {
                return false;
            }
            maxCount = (uint)(MaxSweepTiles / periods) + 1;
        }
        if (maxCount < (uint)stops.Length)
        {
            return false;
        }
        for (int maxSegments = 16; maxSegments != 0; maxSegments /= 2)
        {
            output.Clear();
            if (!PremultiplyColorStops(stops, output, maxSegments))
            {
                return false;
            }
            if ((uint)output.Count <= maxCount)
            {
                return true;
            }
        }
        return false;
    }

    private static Color ColorAt(in ColorStop s0, in ColorStop s1, float offset)
    {
        float t = (offset - s0.Offset) / (s1.Offset - s0.Offset);
        return LerpPremultiplied(s0.Color, s1.Color, t);
    }

    /// <summary><c>hb_color_stops_cut</c>: cuts sorted stops from 0 to 1 down to [from, to], rescaled to [0, 1].</summary>
    public static bool Cut(ColorStopList list, float from, float to)
    {
        Span<ColorStop> stops = list.Span;
        int count = stops.Length;
        if (count == 0 || !(from < to) || !(from < stops[count - 1].Offset) || !(to > stops[0].Offset))
        {
            return false;
        }
        if (to < stops[count - 1].Offset)
        {
            int j = 1;
            while (stops[j].Offset < to)
            {
                j++;
            }
            if (stops[j].Offset > to)
            {
                stops[j] = new ColorStop(to, false, ColorAt(stops[j - 1], stops[j], to));
            }
            count = j + 1;
        }
        int first = 0;
        if (from > stops[0].Offset)
        {
            first = count - 2;
            while (first != 0 && stops[first].Offset > from)
            {
                first--;
            }
            if (stops[first].Offset < from)
            {
                stops[first] = new ColorStop(from, false, ColorAt(stops[first], stops[first + 1], from));
            }
        }
        for (int i = 0; first + i < count; i++)
        {
            stops[i] = stops[first + i] with { Offset = (stops[first + i].Offset - from) / (to - from) };
        }
        list.Shrink(count - first);
        return true;
    }

    /// <summary><c>hb_paint_radial_gradient_circles</c>: two circles with non-negative radii for a radial gradient.</summary>
    public static bool RadialGradientCircles(ColorStopList list, PaintExtend extend,
        ref float x0, ref float y0, ref float r0, ref float x1, ref float y1, ref float r1)
    {
        float dx = x1 - x0, dy = y1 - y0, dr = r1 - r0;
        if (dr == 0f && ((dx == 0f && dy == 0f) || r0 <= 0f))
        {
            return false;
        }
        if (r0 >= 0f && r1 >= 0f)
        {
            return true;
        }
        if ((!(dr > 0f) && !(dr < 0f)) || list.Count == 0)
        {
            return false;
        }
        float tip = -r0 / dr;
        if (!float.IsFinite(tip))
        {
            return false;
        }
        float from = 0f, to = 1f;
        if (extend is PaintExtend.Repeat or PaintExtend.Reflect)
        {
            float periods = dr > 0f ? MathF.Ceiling(tip) : MathF.Floor(tip) - 1f;
            if (extend == PaintExtend.Reflect && (periods % 2f) != 0f)
            {
                periods += dr > 0f ? 1f : -1f;
            }
            from += periods;
            to += periods;
        }
        else if (tip > 0f && tip < 1f)
        {
            if (dr > 0f)
            {
                from = tip;
            }
            else
            {
                to = tip;
            }
            if (!Cut(list, from, to))
            {
                return false;
            }
        }
        else
        {
            if (list.Count < 2)
            {
                return false;
            }
            Color color = list[dr > 0f ? list.Count - 1 : 0].Color;
            for (int i = 0; i < 2; i++)
            {
                list[i] = new ColorStop(i, false, color);
            }
            list.Shrink(2);
            if (dr > 0f)
            {
                from = tip;
                to = tip + 1f;
            }
            else
            {
                from = tip - 1f;
                to = tip;
            }
        }
        float x = x0, y = y0, r = r0;
        x0 = x + (from * dx);
        y0 = y + (from * dy);
        r0 = HbFloat.Max(r + (from * dr), 0f);
        x1 = x + (to * dx);
        y1 = y + (to * dy);
        r1 = HbFloat.Max(r + (to * dr), 0f);
        return true;
    }

    /// <summary>Receives the tiles of <see cref="SweepGradientTiles{TEmit}"/>.</summary>
    public interface ISweepTileSink
    {
        void Patch(float a0, Color c0, float a1, Color c1);
    }

    /// <summary>
    /// <c>hb_paint_sweep_gradient_tiles</c>: splits a sweep gradient over sorted, normalized stops into
    /// two-color angular tiles within 0..2π. May reorder <paramref name="stops"/>.
    /// </summary>
    public static void SweepGradientTiles<TEmit>(Span<ColorStop> stops, PaintExtend extend, float startAngle, float endAngle, ref TEmit emitPatch)
        where TEmit : ISweepTileSink
    {
        int nStops = stops.Length;
        if (nStops == 0)
        {
            return;
        }

        if (startAngle == endAngle)
        {
            if (extend == PaintExtend.Pad)
            {
                if (startAngle > 0f)
                {
                    Emit(ref emitPatch, 0f, stops[0].Color, startAngle, stops[0].Color);
                }
                if (endAngle < HbFloat.TwoPi)
                {
                    Emit(ref emitPatch, endAngle, stops[nStops - 1].Color, HbFloat.TwoPi, stops[nStops - 1].Color);
                }
            }
            return;
        }

        if (endAngle < startAngle)
        {
            (startAngle, endAngle) = (endAngle, startAngle);
            for (int i = 0; i < nStops - 1 - i; i++)
            {
                (stops[i], stops[nStops - 1 - i]) = (stops[nStops - 1 - i], stops[i]);
            }
            for (int i = 0; i < nStops; i++)
            {
                stops[i] = stops[i] with { Offset = 1f - stops[i].Offset };
            }
        }

        float[]? rentedAngles = null;
        Color[]? rentedColors = null;
        Span<float> angles = nStops <= 16 ? stackalloc float[16] : (rentedAngles = System.Buffers.ArrayPool<float>.Shared.Rent(nStops));
        Span<Color> colors = nStops <= 16 ? stackalloc Color[16] : (rentedColors = System.Buffers.ArrayPool<Color>.Shared.Rent(nStops));
        try
        {
            for (int i = 0; i < nStops; i++)
            {
                angles[i] = startAngle + (stops[i].Offset * (endAngle - startAngle));
                colors[i] = stops[i].Color;
            }
            Tiles(ref emitPatch, angles[..nStops], colors[..nStops], extend);
        }
        finally
        {
            if (rentedAngles != null)
            {
                System.Buffers.ArrayPool<float>.Shared.Return(rentedAngles);
            }
            if (rentedColors != null)
            {
                System.Buffers.ArrayPool<Color>.Shared.Return(rentedColors);
            }
        }
    }

    private static void Emit<TEmit>(ref TEmit sink, float a0, Color c0, float a1, Color c1)
        where TEmit : ISweepTileSink
    {
        float t0 = HbFloat.Max(a0, 0f);
        float t1 = HbFloat.Min(a1, HbFloat.TwoPi);
        if (t0 > t1)
        {
            return;
        }
        Color d0 = c0, d1 = c1;
        if (c0 != c1)
        {
            if (t0 != a0)
            {
                d0 = LerpPremultiplied(c0, c1, (t0 - a0) / (a1 - a0));
            }
            if (t1 != a1)
            {
                d1 = LerpPremultiplied(c0, c1, (t1 - a0) / (a1 - a0));
            }
        }
        sink.Patch(t0, d0, t1, d1);
    }

    private static void Tiles<TEmit>(ref TEmit sink, ReadOnlySpan<float> angles, ReadOnlySpan<Color> colors, PaintExtend extend)
        where TEmit : ISweepTileSink
    {
        int nStops = angles.Length;
        if (extend == PaintExtend.Pad)
        {
            int pos;
            Color color0 = colors[0];
            for (pos = 0; pos < nStops; pos++)
            {
                if (angles[pos] >= 0)
                {
                    if (pos > 0)
                    {
                        float f = (0f - angles[pos - 1]) / (angles[pos] - angles[pos - 1]);
                        color0 = LerpPremultiplied(colors[pos - 1], colors[pos], f);
                    }
                    break;
                }
            }
            if (pos == nStops)
            {
                color0 = colors[nStops - 1];
                Emit(ref sink, 0f, color0, HbFloat.TwoPi, color0);
                return;
            }
            Emit(ref sink, 0f, color0, angles[pos], colors[pos]);
            for (pos++; pos < nStops; pos++)
            {
                if (angles[pos] <= HbFloat.TwoPi)
                {
                    Emit(ref sink, angles[pos - 1], colors[pos - 1], angles[pos], colors[pos]);
                }
                else
                {
                    float f = (HbFloat.TwoPi - angles[pos - 1]) / (angles[pos] - angles[pos - 1]);
                    Color color1 = LerpPremultiplied(colors[pos - 1], colors[pos], f);
                    Emit(ref sink, angles[pos - 1], colors[pos - 1], HbFloat.TwoPi, color1);
                    break;
                }
            }
            if (pos == nStops)
            {
                color0 = colors[nStops - 1];
                Emit(ref sink, angles[nStops - 1], color0, HbFloat.TwoPi, color0);
            }
            return;
        }

        float span = angles[nStops - 1] - angles[0];
        if (!(MathF.Abs(span) >= 1e-6f))
        {
            return;
        }
        span = MathF.Abs(span);

        if (span < HbFloat.TwoPi / MaxSweepTiles)
        {
            float r = 0f, g = 0f, b = 0f, a = 0f;
            for (int i = 1; i < nStops; i++)
            {
                float w = (angles[i] - angles[i - 1]) / span * 0.5f;
                float a0 = colors[i - 1].Alpha, a1 = colors[i].Alpha;
                r += w * ((colors[i - 1].Red * a0) + (colors[i].Red * a1));
                g += w * ((colors[i - 1].Green * a0) + (colors[i].Green * a1));
                b += w * ((colors[i - 1].Blue * a0) + (colors[i].Blue * a1));
                a += w * (a0 + a1);
            }
            if (a > 0f)
            {
                r /= a;
                g /= a;
                b /= a;
            }
            Color avg = Rgba(HbFloat.ClampToByte((double)b + 0.5), HbFloat.ClampToByte((double)g + 0.5),
                HbFloat.ClampToByte((double)r + 0.5), HbFloat.ClampToByte((double)a + 0.5));
            Emit(ref sink, 0f, avg, HbFloat.TwoPi, avg);
            return;
        }

        double dk = Math.Floor(-(double)HbFloat.Max(angles[0], angles[nStops - 1]) / (double)span) - 1.0;
        if (!(dk >= -1e18 && dk <= 1e18))
        {
            return;
        }
        uint iterations = 0, tiles = 0;
        for (long l = (long)dk; ; l++)
        {
            for (int i = 1; i < nStops; i++)
            {
                if (iterations++ >= 256 * MaxSweepTiles)
                {
                    return;
                }
                float a0L, a1L;
                Color col0, col1;
                if ((l % 2 != 0) && extend == PaintExtend.Reflect)
                {
                    a0L = angles[0] + angles[nStops - 1] - angles[nStops - i] + (l * span);
                    a1L = angles[0] + angles[nStops - 1] - angles[nStops - 1 - i] + (l * span);
                    col0 = colors[nStops - i];
                    col1 = colors[nStops - 1 - i];
                }
                else
                {
                    a0L = angles[i - 1] + (l * span);
                    a1L = angles[i] + (l * span);
                    col0 = colors[i - 1];
                    col1 = colors[i];
                }
                if (a1L < 0f)
                {
                    continue;
                }
                if (tiles++ >= MaxSweepTiles)
                {
                    return;
                }
                if (a0L < 0f)
                {
                    float f = (0f - a0L) / (a1L - a0L);
                    Color c = LerpPremultiplied(col0, col1, f);
                    Emit(ref sink, 0f, c, a1L, col1);
                }
                else if (a1L >= HbFloat.TwoPi)
                {
                    float f = (HbFloat.TwoPi - a0L) / (a1L - a0L);
                    Color c = LerpPremultiplied(col0, col1, f);
                    Emit(ref sink, a0L, col0, HbFloat.TwoPi, c);
                    return;
                }
                else
                {
                    Emit(ref sink, a0L, col0, a1L, col1);
                }
            }
        }
    }
}
