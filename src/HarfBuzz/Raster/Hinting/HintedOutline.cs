namespace HarfBuzz.Raster.Hinting;

/// <summary>Path verbs of a <see cref="HintedOutline"/> (zeno's <c>Verb</c>).</summary>
public enum OutlineVerb : byte
{
    MoveTo,
    LineTo,
    QuadTo,
    CurveTo,
    Close,
}

/// <summary>
/// A scaled (and possibly hinted) glyph outline in pixels, y up, as swash's <c>Outline</c> holds it: the
/// verbs and points the outline pen received. Buffers are reused across glyphs.
/// </summary>
public sealed class HintedOutline
{
    private float[] _coords = new float[256];
    private OutlineVerb[] _verbs = new OutlineVerb[64];
    private int _coordCount, _verbCount;

    public ReadOnlySpan<OutlineVerb> Verbs => _verbs.AsSpan(0, _verbCount);

    /// <summary>Point coordinates, x then y, in verb order (one point per move/line, two per quad, three per cubic).</summary>
    public ReadOnlySpan<float> Coordinates => _coords.AsSpan(0, _coordCount);

    public bool IsEmpty => _verbCount == 0;

    /// <summary>
    /// The advance width of a TrueType outline that FreeType gives in the same <see cref="HintingMode"/>, in 1/64 pixel
    /// and rounded to whole pixels; in <see cref="HintingMode.Subpixel"/> the rounded linear advance. 0 for CFF outlines,
    /// whose hinting never moves anything horizontally, and when there is no outline. Unlike FreeType, a TrueType font's
    /// <c>hdmx</c> table is not consulted.
    /// </summary>
    public int Advance { get; internal set; }

    public void Clear()
    {
        _coordCount = 0;
        _verbCount = 0;
        Advance = 0;
    }

    private void Verb(OutlineVerb verb)
    {
        if (_verbCount == _verbs.Length)
        {
            Array.Resize(ref _verbs, _verbs.Length * 2);
        }
        _verbs[_verbCount++] = verb;
    }

    private void Point(float x, float y)
    {
        if (_coordCount + 2 > _coords.Length)
        {
            Array.Resize(ref _coords, _coords.Length * 2);
        }
        _coords[_coordCount++] = x;
        _coords[_coordCount++] = y;
    }

    public void MoveTo(float x, float y)
    {
        // swash's Outline::move_to closes an open contour first.
        if (_verbCount > 0 && _verbs[_verbCount - 1] != OutlineVerb.Close)
        {
            Verb(OutlineVerb.Close);
        }
        Point(x, y);
        Verb(OutlineVerb.MoveTo);
    }

    public void LineTo(float x, float y)
    {
        Point(x, y);
        Verb(OutlineVerb.LineTo);
    }

    public void QuadTo(float cx, float cy, float x, float y)
    {
        Point(cx, cy);
        Point(x, y);
        Verb(OutlineVerb.QuadTo);
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        Point(c1x, c1y);
        Point(c2x, c2y);
        Point(x, y);
        Verb(OutlineVerb.CurveTo);
    }

    public void Close() => Verb(OutlineVerb.Close);

    /// <summary>Closes a trailing open contour (swash's <c>maybe_close</c>).</summary>
    public void MaybeClose()
    {
        if (_verbCount > 0 && _verbs[_verbCount - 1] != OutlineVerb.Close)
        {
            Verb(OutlineVerb.Close);
        }
    }

    /// <summary>Replays the outline into <paramref name="sink"/>.</summary>
    public void Emit<TSink>(ref TSink sink)
        where TSink : IGlyphOutlineSink
    {
        var c = _coords;
        int p = 0;
        for (int i = 0; i < _verbCount; i++)
        {
            switch (_verbs[i])
            {
                case OutlineVerb.MoveTo:
                    sink.MoveTo(c[p], c[p + 1]);
                    p += 2;
                    break;
                case OutlineVerb.LineTo:
                    sink.LineTo(c[p], c[p + 1]);
                    p += 2;
                    break;
                case OutlineVerb.QuadTo:
                    sink.QuadraticTo(c[p], c[p + 1], c[p + 2], c[p + 3]);
                    p += 4;
                    break;
                case OutlineVerb.CurveTo:
                    sink.CubicTo(c[p], c[p + 1], c[p + 2], c[p + 3], c[p + 4], c[p + 5]);
                    p += 6;
                    break;
                case OutlineVerb.Close:
                    sink.Close();
                    break;
            }
        }
    }
}

/// <summary>Collects an outline from a font-unit outline sink into a <see cref="HintedOutline"/>.</summary>
internal readonly struct HintedOutlineWriter(HintedOutline outline) : IGlyphOutlineSink
{
    public void MoveTo(float x, float y) => outline.MoveTo(x, y);

    public void LineTo(float x, float y) => outline.LineTo(x, y);

    public void QuadraticTo(float cx, float cy, float x, float y) => outline.QuadTo(cx, cy, x, y);

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => outline.CubicTo(c1x, c1y, c2x, c2y, x, y);

    public void Close() => outline.Close();
}
