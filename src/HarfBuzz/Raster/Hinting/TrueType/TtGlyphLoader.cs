// Port of skrifa 0.40 outline/glyf/mod.rs (FreeTypeScaler: load, load_simple, load_composite,
// phantom points, gvar deltas), outline/glyf/outline.rs (Outline sizes, ScaledOutline) and outline/glyf/memory.rs.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.TrueType;

/// <summary>Per-glyph buffers of the TrueType loader (skrifa's <c>FreeTypeOutlineMemory</c>), grown as needed and reused.</summary>
internal sealed class TtGlyphScratch
{
    public TtPoint[] Scaled = [];
    public TtPoint[] Unscaled = [];
    public TtPoint[] OriginalScaled = [];
    public byte[] Flags = [];
    public ushort[] Contours = [];
    public int[] Stack = [];
    public int[] Cvt = [];
    public int[] Storage = [];
    public TtPoint[] TwilightScaled = [];
    public TtPoint[] TwilightOriginal = [];
    public byte[] TwilightFlags = [];
    public TtPoint[] Deltas = [];
    public TtPoint[] IupBuffer = [];
    public TtPoint[] CompositeDeltas = [];

    public void Ensure(int points, int otherPoints, int contours, TtHintInstance? hinter)
    {
        TtHintInstance.Grow(ref Scaled, points);
        TtHintInstance.Grow(ref Flags, points);
        TtHintInstance.Grow(ref Unscaled, otherPoints);
        TtHintInstance.Grow(ref OriginalScaled, otherPoints);
        TtHintInstance.Grow(ref Contours, contours);
        Array.Clear(Scaled, 0, points);
        Array.Clear(Flags, 0, points);
        Array.Clear(Unscaled, 0, otherPoints);
        Array.Clear(OriginalScaled, 0, otherPoints);
        TtHintInstance.Grow(ref Deltas, otherPoints);
        TtHintInstance.Grow(ref IupBuffer, otherPoints);
        if (hinter is not null)
        {
            TtHintInstance.Grow(ref Stack, hinter.MaxStack);
            TtHintInstance.Grow(ref Cvt, hinter.CvtCount);
            TtHintInstance.Grow(ref Storage, hinter.StorageCount);
            TtHintInstance.Grow(ref TwilightScaled, hinter.TwilightCount);
            TtHintInstance.Grow(ref TwilightOriginal, hinter.TwilightCount);
            TtHintInstance.Grow(ref TwilightFlags, hinter.TwilightCount);
        }
    }
}

/// <summary>
/// Loads, scales to 26.6 and (optionally) hints a TrueType glyph like skrifa's <c>FreeTypeScaler</c>, then
/// converts it to a path in FreeType's style (<c>to_path</c>) into a <see cref="HintedOutline"/>.
/// </summary>
internal sealed class TtGlyphLoader
{
    private const int PhantomCount = 4;
    private const int RecursionLimit = 32;
    private const int MaxPoints = ushort.MaxValue;

    private const ushort ArgsAreWords = 0x0001;
    private const ushort ArgsAreXYValues = 0x0002;
    private const ushort RoundXYToGrid = 0x0004;
    private const ushort HaveScale = 0x0008;
    private const ushort MoreComponents = 0x0020;
    private const ushort HaveXYScale = 0x0040;
    private const ushort HaveTwoByTwo = 0x0080;
    private const ushort HaveInstructions = 0x0100;
    private const ushort UseMyMetrics = 0x0200;
    private const ushort ScaledComponentOffset = 0x0800;
    private const ushort UnscaledComponentOffset = 0x1000;

    public readonly TtGlyphScratch Scratch = new();

    private TtOutlines _outlines = null!;
    private TtHintInstance? _hinter;
    private int _pointCount, _contourCount;
    private int _scale;
    private bool _isScaled, _isHinted;
    private readonly TtPoint[] _phantom = new TtPoint[PhantomCount];
    private readonly TtPoint[] _savedPhantom = new TtPoint[PhantomCount * (RecursionLimit + 2)];
    private short[] _coords = [];
    private TtGvar? _gvar;
    private int _componentDeltaCount;

    private struct Sizes
    {
        public int Points, Contours, MaxOtherPoints;
        public bool HasHinting;
    }

    private sealed class LoadException : Exception;

    private static readonly LoadException s_failed = new();

    /// <summary>
    /// Draws <paramref name="glyph"/> at <paramref name="ppem"/> pixels per em into <paramref name="output"/>,
    /// hinted by <paramref name="hinter"/> when it is not null, at the normalized variation
    /// <paramref name="coords"/> (empty at the default location, as skrifa's effective coordinates). Returns
    /// false when the glyph cannot be drawn.
    /// </summary>
    public bool Draw(TtOutlines outlines, int glyph, float? ppem, TtHintInstance? hinter, short[] coords, HintedOutline output)
    {
        output.Clear();
        _outlines = outlines;
        _hinter = hinter;
        _coords = coords;
        _gvar = coords.Length != 0 ? outlines.Gvar : null;
        _componentDeltaCount = 0;
        if (glyph >= outlines.GlyphCount)
        {
            return false;
        }
        (_isScaled, _scale) = hinter is null ? outlines.ComputeScale(ppem) : outlines.ComputeHintedScale(ppem);
        _isHinted = hinter is not null && _isScaled;
        _pointCount = 0;
        _contourCount = 0;
        try
        {
            if (!outlines.TryGetGlyphData(glyph, out var data))
            {
                return false;
            }
            var sizes = new Sizes();
            if (!data.IsEmpty)
            {
                Measure(data.Span, ref sizes, 0);
            }
            sizes.Points += PhantomCount;
            if (sizes.Points > MaxPoints)
            {
                return false;
            }
            Scratch.Ensure(sizes.Points, Math.Max(sizes.MaxOtherPoints, PhantomCount), sizes.Contours, _isHinted ? hinter : null);
            Load(data, glyph, 0);
        }
        catch (LoadException)
        {
            return false;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return false;
        }
        // ScaledOutline::new: shift by the first phantom point.
        int xShift = _phantom[0].X;
        var points = Scratch.Scaled;
        if (xShift != 0)
        {
            for (int i = 0; i < _pointCount; i++)
            {
                points[i].X -= xShift;
            }
        }
        bool ok = ToPath(points, Scratch.Flags, Scratch.Contours, _pointCount, _contourCount, output);
        // FreeType rounds the advance of every glyph loaded with hinting (ft_glyphslot_grid_fit_metrics).
        output.Advance = HintMath.RoundF26Dot6(unchecked(_phantom[1].X - xShift));
        return ok;
    }

    /// <summary>
    /// skrifa's <c>draw_unscaled</c> for glyf (used by the automatic hinter): loads <paramref name="glyph"/> unscaled. The
    /// points are left in <see cref="TtGlyphScratch.Scaled"/> in font units × 64, shifted by the first phantom point,
    /// with their on-curve flags in <see cref="TtGlyphScratch.Flags"/> and the contour end points in
    /// <see cref="TtGlyphScratch.Contours"/>; <paramref name="advanceWidth"/> is the phantom advance in font units.
    /// The glyph is varied at <paramref name="coords"/> (gvar deltas rounded to font units, as skrifa does unscaled).
    /// </summary>
    public bool LoadUnscaled(TtOutlines outlines, int glyph, short[] coords, out int pointCount, out int contourCount, out int advanceWidth)
    {
        pointCount = 0;
        contourCount = 0;
        advanceWidth = 0;
        _outlines = outlines;
        _hinter = null;
        _coords = coords;
        _gvar = coords.Length != 0 ? outlines.Gvar : null;
        _componentDeltaCount = 0;
        if (glyph >= outlines.GlyphCount)
        {
            return false;
        }
        (_isScaled, _scale) = outlines.ComputeScale(null);
        _isHinted = false;
        _pointCount = 0;
        _contourCount = 0;
        try
        {
            if (!outlines.TryGetGlyphData(glyph, out var data))
            {
                return false;
            }
            var sizes = new Sizes();
            if (!data.IsEmpty)
            {
                Measure(data.Span, ref sizes, 0);
            }
            sizes.Points += PhantomCount;
            if (sizes.Points > MaxPoints)
            {
                return false;
            }
            Scratch.Ensure(sizes.Points, Math.Max(sizes.MaxOtherPoints, PhantomCount), sizes.Contours, null);
            Load(data, glyph, 0);
        }
        catch (LoadException)
        {
            return false;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return false;
        }
        int xShift = _phantom[0].X;
        var points = Scratch.Scaled;
        if (xShift != 0)
        {
            for (int i = 0; i < _pointCount; i++)
            {
                points[i].X -= xShift;
            }
        }
        pointCount = _pointCount;
        contourCount = _contourCount;
        advanceWidth = unchecked(_phantom[1].X - _phantom[0].X) >> 6;
        return true;
    }

    // ------------------------------------------------------------------ sizes (glyf::Outlines::outline_rec)

    private void Measure(ReadOnlySpan<byte> glyph, ref Sizes sizes, int depth)
    {
        if (depth > RecursionLimit)
        {
            throw s_failed;
        }
        short numberOfContours = I16(glyph, 0);
        if (numberOfContours >= 0)
        {
            ReadSimpleHeader(glyph, numberOfContours, out int numPoints, out int instructionLength, out _);
            sizes.Points += numPoints;
            sizes.Contours += numberOfContours;
            sizes.HasHinting |= instructionLength != 0;
            sizes.MaxOtherPoints = Math.Max(sizes.MaxOtherPoints, numPoints + PhantomCount);
            return;
        }
        int pointBase = sizes.Points;
        var components = new ComponentReader(glyph);
        while (components.Next(out var component))
        {
            if (!_outlines.TryGetGlyphData(component.Glyph, out var componentData))
            {
                throw s_failed;
            }
            if (componentData.IsEmpty)
            {
                continue;
            }
            Measure(componentData.Span, ref sizes, depth + 1);
        }
        var instructions = components.Instructions(glyph);
        if (!instructions.IsEmpty)
        {
            sizes.MaxOtherPoints = Math.Max(sizes.MaxOtherPoints, sizes.Points - pointBase + PhantomCount);
            sizes.HasHinting = true;
        }
    }

    /// <summary>Parses a simple glyph's header like read-fonts' <c>SimpleGlyph</c>: point count, instructions, offset of the flags.</summary>
    private static void ReadSimpleHeader(ReadOnlySpan<byte> glyph, int numberOfContours, out int numPoints, out int instructionLength, out int flagsOffset)
    {
        int p = 10 + numberOfContours * 2;
        if (p + 2 > glyph.Length)
        {
            throw s_failed;
        }
        numPoints = numberOfContours > 0 ? U16(glyph, p - 2) + 1 : 0;
        instructionLength = U16(glyph, p);
        flagsOffset = p + 2 + instructionLength;
        if (flagsOffset > glyph.Length)
        {
            throw s_failed;
        }
    }

    // ------------------------------------------------------------------ loading (Scaler::load)

    private void Load(ReadOnlyMemory<byte> data, int glyph, int depth)
    {
        if (depth > RecursionLimit)
        {
            throw s_failed;
        }
        var span = data.Span;
        int xMin = 0, xMax = 0, yMax = 0;
        if (!data.IsEmpty)
        {
            xMin = I16(span, 2);
            xMax = I16(span, 6);
            yMax = I16(span, 8);
        }
        int lsb = _outlines.LeftSideBearing(glyph);
        int advance = _outlines.AdvanceWidth(glyph);
        int ascent = _outlines.TypoAscender, descent = _outlines.TypoDescender;
        int tsb = ascent - yMax;
        int vadvance = ascent - descent;
        _phantom[0] = new TtPoint(xMin - lsb, 0);
        _phantom[1] = new TtPoint(_phantom[0].X + advance, 0);
        _phantom[2] = new TtPoint(0, yMax + tsb);
        _phantom[3] = new TtPoint(0, _phantom[2].Y - vadvance);
        _ = xMax;
        if (data.IsEmpty)
        {
            LoadEmpty(glyph);
        }
        else if (I16(span, 0) >= 0)
        {
            LoadSimple(data, glyph);
        }
        else
        {
            LoadComposite(data, glyph, depth);
        }
    }

    private void LoadEmpty(int glyph)
    {
        if (_gvar is { } gvar)
        {
            // Only the horizontal phantom points take deltas (rounded to font units).
            Span<TtPoint> deltas = stackalloc TtPoint[PhantomCount];
            bool found;
            try
            {
                found = gvar.PhantomPointDeltas(_outlines, _coords, glyph, deltas);
            }
            catch (TtVariationException)
            {
                found = false;
            }
            if (found)
            {
                for (int i = 0; i < 2; i++)
                {
                    _phantom[i].X += HintMath.FixedToInt(deltas[i].X);
                    _phantom[i].Y += HintMath.FixedToInt(deltas[i].Y);
                }
            }
        }
        for (int i = 0; i < PhantomCount; i++)
        {
            TtPoint p = _phantom[i];
            _phantom[i] = _isScaled ? new TtPoint(HintMath.Mul(p.X, _scale), HintMath.Mul(p.Y, _scale)) : new TtPoint(p.X << 6, p.Y << 6);
        }
    }

    private void LoadSimple(ReadOnlyMemory<byte> data, int glyph)
    {
        var span = data.Span;
        int numberOfContours = I16(span, 0);
        ReadSimpleHeader(span, numberOfContours, out int pointCount, out int instructionLength, out int flagsOffset);
        int pointsStart = _pointCount;
        int phantomStart = pointCount;
        int otherPointsEnd = pointCount + PhantomCount;
        var scaled = Scratch.Scaled;
        var flags = Scratch.Flags;
        var unscaled = Scratch.Unscaled;
        if (pointsStart + otherPointsEnd > scaled.Length || otherPointsEnd > unscaled.Length)
        {
            throw s_failed;
        }
        ReadPoints(span, flagsOffset, pointCount, unscaled, flags, pointsStart);
        int contoursStart = _contourCount;
        var contours = Scratch.Contours;
        int lastEnd = 0;
        for (int i = 0; i < numberOfContours; i++)
        {
            int endPt = U16(span, 10 + i * 2);
            if (endPt < lastEnd)
            {
                throw s_failed;
            }
            lastEnd = endPt;
            contours[contoursStart + i] = (ushort)endPt;
        }
        _pointCount += pointCount;
        _contourCount += numberOfContours;
        for (int i = 0; i < PhantomCount; i++)
        {
            unscaled[phantomStart + i] = _phantom[i];
            flags[pointsStart + phantomStart + i] = 0;
        }
        bool haveDeltas = false;
        var deltas = Scratch.Deltas;
        if (_gvar is { } gvar)
        {
            try
            {
                TtGlyphDeltas.Simple(gvar, glyph, _coords, unscaled.AsSpan(0, otherPointsEnd), flags.AsSpan(pointsStart, otherPointsEnd),
                    contours.AsSpan(contoursStart, numberOfContours), Scratch.IupBuffer.AsSpan(0, otherPointsEnd), deltas.AsSpan(0, otherPointsEnd));
                haveDeltas = true;
            }
            catch (TtVariationException)
            {
            }
        }
        var instructions = data.Slice(10 + numberOfContours * 2 + 2, instructionLength);
        bool isHinted = _isHinted;
        if (_isScaled)
        {
            int scale = _scale;
            if (haveDeltas)
            {
                // (unscaled + delta as 26.6) * scale, back from 26.6 · 64 to 26.6 with rounding.
                for (int i = 0; i < otherPointsEnd; i++)
                {
                    TtPoint u = unscaled[i], d = deltas[i];
                    scaled[pointsStart + i] = new TtPoint(
                        HintMath.F26Dot6ToInt(HintMath.Mul(unchecked((u.X << 6) + HintMath.FixedToF26Dot6(d.X)), scale)),
                        HintMath.F26Dot6ToInt(HintMath.Mul(unchecked((u.Y << 6) + HintMath.FixedToF26Dot6(d.Y)), scale)));
                }
                if (_outlines.HasHvar)
                {
                    // FreeType rounds HVAR deltas to font units; skrifa mimics that for the phantom points.
                    for (int i = phantomStart; i < otherPointsEnd; i++)
                    {
                        TtPoint u = unscaled[i], d = deltas[i];
                        scaled[pointsStart + i] = new TtPoint(
                            HintMath.F26Dot6ToInt(HintMath.Mul(unchecked((u.X << 6) + (HintMath.FixedToInt(d.X) << 6)), scale)),
                            HintMath.F26Dot6ToInt(HintMath.Mul(unchecked((u.Y << 6) + (HintMath.FixedToInt(d.Y) << 6)), scale)));
                    }
                }
                if (isHinted)
                {
                    // The interpreter's unscaled points get the deltas rounded to font units.
                    for (int i = 0; i < otherPointsEnd; i++)
                    {
                        unscaled[i].X = unchecked(unscaled[i].X + HintMath.FixedToInt(deltas[i].X));
                        unscaled[i].Y = unchecked(unscaled[i].Y + HintMath.FixedToInt(deltas[i].Y));
                    }
                }
            }
            else
            {
                for (int i = 0; i < otherPointsEnd; i++)
                {
                    scaled[pointsStart + i] = new TtPoint(HintMath.Mul(unscaled[i].X, scale), HintMath.Mul(unscaled[i].Y, scale));
                }
            }
        }
        else
        {
            if (haveDeltas)
            {
                for (int i = 0; i < otherPointsEnd; i++)
                {
                    unscaled[i].X = unchecked(unscaled[i].X + HintMath.FixedToInt(deltas[i].X));
                    unscaled[i].Y = unchecked(unscaled[i].Y + HintMath.FixedToInt(deltas[i].Y));
                }
            }
            for (int i = 0; i < otherPointsEnd; i++)
            {
                scaled[pointsStart + i] = new TtPoint(unscaled[i].X << 6, unscaled[i].Y << 6);
            }
        }
        for (int i = 0; i < PhantomCount; i++)
        {
            _phantom[i] = scaled[pointsStart + phantomStart + i];
        }
        if (_hinter is { } hinter && isHinted)
        {
            if (!instructions.IsEmpty)
            {
                var original = Scratch.OriginalScaled;
                Array.Copy(scaled, pointsStart, original, 0, otherPointsEnd);
                for (int i = phantomStart; i < otherPointsEnd; i++)
                {
                    ref TtPoint p = ref scaled[pointsStart + i];
                    p.X = HintMath.RoundF26Dot6(p.X);
                    p.Y = HintMath.RoundF26Dot6(p.Y);
                }
                hinter.Engine.Glyph.Set(unscaled, otherPointsEnd, original, scaled, flags, pointsStart, otherPointsEnd, contours, contoursStart, numberOfContours);
                hinter.Hint(_outlines, Scratch, instructions, false, _coords, _coords.Length, out bool backCompat);
                if (!backCompat)
                {
                    for (int i = 0; i < PhantomCount; i++)
                    {
                        _phantom[i] = scaled[pointsStart + phantomStart + i];
                    }
                }
            }
            else if (!hinter.BackwardCompatibility)
            {
                for (int i = 0; i < PhantomCount; i++)
                {
                    TtPoint p = scaled[pointsStart + phantomStart + i];
                    _phantom[i] = new TtPoint(HintMath.RoundF26Dot6(p.X), HintMath.RoundF26Dot6(p.Y));
                }
            }
        }
        if (pointsStart != 0)
        {
            for (int i = 0; i < numberOfContours; i++)
            {
                contours[contoursStart + i] += (ushort)pointsStart;
            }
        }
    }

    /// <summary>read-fonts' <c>read_points_fast</c>: flags (on-curve bit only) and absolute coordinates.</summary>
    private static void ReadPoints(ReadOnlySpan<byte> glyph, int offset, int count, TtPoint[] points, byte[] flags, int flagBase)
    {
        int p = offset;
        int available = Math.Min(count, glyph.Length - p);
        int i = 0;
        int read = 0;
        while (read < available)
        {
            byte flag = glyph[p + read];
            read++;
            if ((flag & 0x08) != 0)
            {
                if (read >= available)
                {
                    throw s_failed;
                }
                int repeat = Math.Min(glyph[p + read] + 1, count - i);
                read++;
                for (int k = 0; k < repeat; k++)
                {
                    flags[flagBase + i + k] = flag;
                }
                i += repeat;
            }
            else
            {
                flags[flagBase + i] = flag;
                i++;
            }
            if (i == count)
            {
                break;
            }
        }
        // Flags never read keep their initial (zero) value, as in read-fonts.
        p += read;
        int x = 0;
        for (int k = 0; k < count; k++)
        {
            byte flag = flags[flagBase + k];
            int delta = 0;
            if ((flag & 0x02) != 0)
            {
                if (p + 1 > glyph.Length)
                {
                    throw s_failed;
                }
                delta = glyph[p++];
                if ((flag & 0x10) == 0)
                {
                    delta = -delta;
                }
            }
            else if ((flag & 0x10) == 0)
            {
                if (p + 2 > glyph.Length)
                {
                    throw s_failed;
                }
                delta = I16(glyph, p);
                p += 2;
            }
            x = unchecked(x + delta);
            points[k].X = x;
        }
        int y = 0;
        for (int k = 0; k < count; k++)
        {
            byte flag = flags[flagBase + k];
            int delta = 0;
            if ((flag & 0x04) != 0)
            {
                if (p + 1 > glyph.Length)
                {
                    throw s_failed;
                }
                delta = glyph[p++];
                if ((flag & 0x20) == 0)
                {
                    delta = -delta;
                }
            }
            else if ((flag & 0x20) == 0)
            {
                if (p + 2 > glyph.Length)
                {
                    throw s_failed;
                }
                delta = I16(glyph, p);
                p += 2;
            }
            y = unchecked(y + delta);
            points[k].Y = y;
            flags[flagBase + k] = (byte)(flag & PointFlag.OnCurve);
        }
    }

    private void LoadComposite(ReadOnlyMemory<byte> data, int glyph, int depth)
    {
        var span = data.Span;
        int scale = _scale;
        int pointBase = _pointCount;
        int contourBase = _contourCount;
        // Per-component deltas (offsets) and phantom deltas, on a stack for nested composites.
        bool haveDeltas = false;
        int deltaBase = _componentDeltaCount;
        if (_gvar is { } gvar)
        {
            int count = PhantomCount;
            var counter = new ComponentReader(span);
            while (counter.Next(out _))
            {
                count++;
            }
            if (Scratch.CompositeDeltas.Length < deltaBase + count)
            {
                Array.Resize(ref Scratch.CompositeDeltas, Math.Max(deltaBase + count, Scratch.CompositeDeltas.Length * 2));
            }
            var deltas = Scratch.CompositeDeltas.AsSpan(deltaBase, count);
            try
            {
                TtGlyphDeltas.Composite(gvar, glyph, _coords, deltas);
                for (int i = 0; i < PhantomCount; i++)
                {
                    TtPoint d = deltas[count - PhantomCount + i];
                    _phantom[i].X = unchecked(_phantom[i].X + HintMath.FixedToInt(d.X));
                    _phantom[i].Y = unchecked(_phantom[i].Y + HintMath.FixedToInt(d.Y));
                }
                haveDeltas = true;
            }
            catch (TtVariationException)
            {
            }
            _componentDeltaCount += count;
        }
        if (_isScaled)
        {
            for (int i = 0; i < PhantomCount; i++)
            {
                _phantom[i] = new TtPoint(HintMath.Mul(_phantom[i].X, scale), HintMath.Mul(_phantom[i].Y, scale));
            }
        }
        else
        {
            for (int i = 0; i < PhantomCount; i++)
            {
                _phantom[i] = new TtPoint(_phantom[i].X << 6, _phantom[i].Y << 6);
            }
        }
        var scaledPoints = Scratch.Scaled;
        var components = new ComponentReader(span);
        int saveBase = (depth + 1) * PhantomCount;
        int componentIndex = -1;
        while (components.Next(out var component))
        {
            componentIndex++;
            Array.Copy(_phantom, 0, _savedPhantom, saveBase, PhantomCount);
            int startPoint = _pointCount;
            if (!_outlines.TryGetGlyphData(component.Glyph, out var componentData))
            {
                throw s_failed;
            }
            Load(componentData, component.Glyph, depth + 1);
            scaledPoints = Scratch.Scaled;
            int endPoint = _pointCount;
            if ((component.Flags & UseMyMetrics) == 0)
            {
                Array.Copy(_savedPhantom, saveBase, _phantom, 0, PhantomCount);
            }
            int xx = component.Xx * 4, yx = component.Yx * 4, xy = component.Xy * 4, yy = component.Yy * 4;
            bool haveXform = (component.Flags & (HaveScale | HaveXYScale | HaveTwoByTwo)) != 0;
            if (haveXform)
            {
                for (int i = startPoint; i < endPoint; i++)
                {
                    ref TtPoint point = ref scaledPoints[i];
                    if (_isScaled)
                    {
                        int x = HintMath.Mul(point.X, xx) + HintMath.Mul(point.Y, xy);
                        int y = HintMath.Mul(point.X, yx) + HintMath.Mul(point.Y, yy);
                        point.X = x;
                        point.Y = y;
                    }
                    else
                    {
                        int ux = HintMath.F26Dot6ToInt(point.X), uy = HintMath.F26Dot6ToInt(point.Y);
                        int x = HintMath.Mul(ux, xx) + HintMath.Mul(uy, xy);
                        int y = HintMath.Mul(ux, yx) + HintMath.Mul(uy, yy);
                        point.X = x << 6;
                        point.Y = y << 6;
                    }
                }
            }
            TtPoint anchorOffset;
            if (component.IsOffset)
            {
                int x = component.Arg1, y = component.Arg2;
                if (haveXform && (component.Flags & (ScaledComponentOffset | UnscaledComponentOffset)) == ScaledComponentOffset)
                {
                    x = HintMath.Mul(x, Hypot(xx, xy));
                    y = HintMath.Mul(y, Hypot(yy, yx));
                }
                if (haveDeltas)
                {
                    // FreeType rounds component offset deltas to font units.
                    TtPoint d = Scratch.CompositeDeltas[deltaBase + componentIndex];
                    x = unchecked(x + HintMath.FixedToInt(d.X));
                    y = unchecked(y + HintMath.FixedToInt(d.Y));
                }
                if (_isScaled)
                {
                    anchorOffset = new TtPoint(HintMath.Mul(x, scale), HintMath.Mul(y, scale));
                    if (_isHinted && (component.Flags & RoundXYToGrid) != 0)
                    {
                        anchorOffset.Y = HintMath.RoundF26Dot6(anchorOffset.Y);
                    }
                }
                else
                {
                    anchorOffset = new TtPoint(x << 6, y << 6);
                }
            }
            else
            {
                int basePoint = pointBase + component.Arg1;
                int componentPoint = startPoint + component.Arg2;
                if (basePoint >= scaledPoints.Length || componentPoint >= scaledPoints.Length)
                {
                    throw s_failed;
                }
                TtPoint b = scaledPoints[basePoint], c = scaledPoints[componentPoint];
                anchorOffset = new TtPoint(b.X - c.X, b.Y - c.Y);
            }
            if (anchorOffset.X != 0 || anchorOffset.Y != 0)
            {
                for (int i = startPoint; i < endPoint; i++)
                {
                    scaledPoints[i].X += anchorOffset.X;
                    scaledPoints[i].Y += anchorOffset.Y;
                }
            }
        }
        if (haveDeltas)
        {
            _componentDeltaCount = deltaBase;
        }
        if (_hinter is { } hinter && _isHinted)
        {
            var instructions = components.InstructionsMemory(data);
            if (!instructions.IsEmpty)
            {
                int startPoint = pointBase;
                int endPoint = _pointCount + PhantomCount;
                int count = endPoint - startPoint;
                int phantomStart = count - PhantomCount;
                var flags = Scratch.Flags;
                if (endPoint > scaledPoints.Length || count > Scratch.Unscaled.Length)
                {
                    throw s_failed;
                }
                for (int i = 0; i < PhantomCount; i++)
                {
                    scaledPoints[startPoint + phantomStart + i] = _phantom[i];
                    flags[startPoint + phantomStart + i] = 0;
                }
                var unscaled = Scratch.Unscaled;
                Array.Copy(scaledPoints, startPoint, unscaled, 0, count);
                var original = Scratch.OriginalScaled;
                Array.Copy(scaledPoints, startPoint, original, 0, count);
                for (int i = phantomStart; i < count; i++)
                {
                    ref TtPoint p = ref scaledPoints[startPoint + i];
                    p.X = HintMath.RoundF26Dot6(p.X);
                    p.Y = HintMath.RoundF26Dot6(p.Y);
                }
                for (int i = 0; i < count; i++)
                {
                    flags[startPoint + i] &= unchecked((byte)~PointFlag.Touched);
                }
                var contours = Scratch.Contours;
                int contourCount = _contourCount - contourBase;
                if (pointBase != 0)
                {
                    for (int i = 0; i < contourCount; i++)
                    {
                        contours[contourBase + i] -= (ushort)pointBase;
                    }
                }
                hinter.Engine.Glyph.Set(unscaled, count, original, scaledPoints, flags, startPoint, count, contours, contourBase, contourCount);
                hinter.Hint(_outlines, Scratch, instructions, true, _coords, _coords.Length, out bool backCompat);
                if (!backCompat)
                {
                    for (int i = 0; i < PhantomCount; i++)
                    {
                        _phantom[i] = scaledPoints[startPoint + phantomStart + i];
                    }
                }
                if (pointBase != 0)
                {
                    for (int i = 0; i < contourCount; i++)
                    {
                        contours[contourBase + i] += (ushort)pointBase;
                    }
                }
            }
        }
    }

    private static int Hypot(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        return a > b ? a + ((3 * b) >> 3) : b + ((3 * a) >> 3);
    }

    private struct Component
    {
        public ushort Flags;
        public ushort Glyph;
        public bool IsOffset;
        public int Arg1, Arg2;
        public short Xx, Yx, Xy, Yy;
    }

    /// <summary>read-fonts' <c>ComponentIter</c>: stops at the last component or at truncated data.</summary>
    private ref struct ComponentReader(ReadOnlySpan<byte> glyph)
    {
        private readonly ReadOnlySpan<byte> _glyph = glyph;
        private int _p = 10;
        private bool _done;
        private ushort _lastFlags;

        public bool Next(out Component component)
        {
            component = default;
            if (_done)
            {
                return false;
            }
            var g = _glyph;
            if (_p + 4 > g.Length)
            {
                _done = true;
                return false;
            }
            ushort flags = U16(g, _p);
            _lastFlags = flags;
            component.Flags = flags;
            component.Glyph = U16(g, _p + 2);
            _p += 4;
            bool words = (flags & ArgsAreWords) != 0;
            bool xy = (flags & ArgsAreXYValues) != 0;
            int argSize = words ? 4 : 2;
            if (_p + argSize > g.Length)
            {
                _done = true;
                return false;
            }
            component.IsOffset = xy;
            if (words)
            {
                component.Arg1 = xy ? I16(g, _p) : U16(g, _p);
                component.Arg2 = xy ? I16(g, _p + 2) : U16(g, _p + 2);
            }
            else
            {
                component.Arg1 = xy ? (sbyte)g[_p] : g[_p];
                component.Arg2 = xy ? (sbyte)g[_p + 1] : g[_p + 1];
            }
            _p += argSize;
            component.Xx = 0x4000;
            component.Yy = 0x4000;
            if ((flags & HaveScale) != 0)
            {
                if (_p + 2 > g.Length)
                {
                    _done = true;
                    return false;
                }
                component.Xx = component.Yy = I16(g, _p);
                _p += 2;
            }
            else if ((flags & HaveXYScale) != 0)
            {
                if (_p + 4 > g.Length)
                {
                    _done = true;
                    return false;
                }
                component.Xx = I16(g, _p);
                component.Yy = I16(g, _p + 2);
                _p += 4;
            }
            else if ((flags & HaveTwoByTwo) != 0)
            {
                if (_p + 8 > g.Length)
                {
                    _done = true;
                    return false;
                }
                component.Xx = I16(g, _p);
                component.Yx = I16(g, _p + 2);
                component.Xy = I16(g, _p + 4);
                component.Yy = I16(g, _p + 6);
                _p += 8;
            }
            _done = (flags & MoreComponents) == 0;
            return true;
        }

        /// <summary>The composite's instructions after the components have been read (read-fonts' <c>count_and_instructions</c>).</summary>
        public ReadOnlySpan<byte> Instructions(ReadOnlySpan<byte> glyph)
        {
            var (start, length) = InstructionRange();
            return length > 0 ? glyph.Slice(start, length) : default;
        }

        public ReadOnlyMemory<byte> InstructionsMemory(ReadOnlyMemory<byte> glyph)
        {
            var (start, length) = InstructionRange();
            return length > 0 ? glyph.Slice(start, length) : default;
        }

        private (int Start, int Length) InstructionRange()
        {
            while (Next(out _))
            {
            }
            if ((_lastFlags & HaveInstructions) == 0 || _p + 2 > _glyph.Length)
            {
                return (0, 0);
            }
            int length = U16(_glyph, _p);
            return _p + 2 + length <= _glyph.Length ? (_p + 2, length) : (0, 0);
        }
    }

    // ------------------------------------------------------------------ to_path (FreeType style)

    private static bool ToPath(TtPoint[] points, byte[] flags, ushort[] contours, int pointCount, int contourCount, HintedOutline output)
    {
        for (int c = 0; c < contourCount; c++)
        {
            int start = c > 0 ? contours[c - 1] + 1 : 0;
            int end = contours[c];
            if (end < start || end >= pointCount)
            {
                output.Clear();
                return false;
            }
            ContourToPath(points, flags, start, end, output);
        }
        return true;
    }

    private static float F(int v) => v * (1f / 64f);

    private static int Mid(int a, int b) => unchecked(a + b) / 2;

    internal static void ContourToPath(TtPoint[] points, byte[] flags, int start, int end, HintedOutline output)
    {
        bool firstOn = (flags[start] & PointFlag.OnCurve) != 0;
        bool lastOn = (flags[end] & PointFlag.OnCurve) != 0;
        TtPoint startPoint;
        int from = start, to = end;
        if (!firstOn)
        {
            if (lastOn)
            {
                startPoint = points[end];
                to = end - 1;
            }
            else
            {
                startPoint = new TtPoint(Mid(points[end].X, points[start].X), Mid(points[end].Y, points[start].Y));
            }
        }
        else
        {
            startPoint = points[start];
            from = start + 1;
        }
        output.MoveTo(F(startPoint.X), F(startPoint.Y));
        bool pending = false;
        TtPoint quad = default;
        for (int i = from; i <= to; i++)
        {
            TtPoint point = points[i];
            bool on = (flags[i] & PointFlag.OnCurve) != 0;
            if (!pending)
            {
                if (!on)
                {
                    quad = point;
                    pending = true;
                }
                else
                {
                    output.LineTo(F(point.X), F(point.Y));
                }
            }
            else if (!on)
            {
                output.QuadTo(F(quad.X), F(quad.Y), F(Mid(quad.X, point.X)), F(Mid(quad.Y, point.Y)));
                quad = point;
            }
            else
            {
                output.QuadTo(F(quad.X), F(quad.Y), F(point.X), F(point.Y));
                pending = false;
            }
        }
        if (pending)
        {
            output.QuadTo(F(quad.X), F(quad.Y), F(startPoint.X), F(startPoint.Y));
        }
        output.Close();
    }
}
