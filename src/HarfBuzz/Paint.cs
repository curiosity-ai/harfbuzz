// Port of hb-paint.h / hb-paint.hh / hb-common.h (hb_color_t): the paint callbacks that color
// glyphs (COLR, CBDT, sbix) are painted with, and the transform helpers they push.
namespace HarfBuzz;

/// <summary>A color as HarfBuzz packs it (<c>hb_color_t</c>): B, G, R, A from the high byte down, not premultiplied.</summary>
public readonly record struct Color(uint Value)
{
    public static Color FromBgra(byte b, byte g, byte r, byte a) => new(((uint)b << 24) | ((uint)g << 16) | ((uint)r << 8) | a);

    public static Color FromRgba(byte r, byte g, byte b, byte a) => FromBgra(b, g, r, a);

    public static Color Black => FromBgra(0, 0, 0, 255);

    public byte Blue => (byte)(Value >> 24);

    public byte Green => (byte)(Value >> 16);

    public byte Red => (byte)(Value >> 8);

    public byte Alpha => (byte)Value;

    public Color WithAlpha(byte alpha) => new((Value & 0xFFFFFF00) | alpha);

    public override string ToString() => $"#{Red:X2}{Green:X2}{Blue:X2}{Alpha:X2}";
}

/// <summary>A color stop of a gradient (<c>hb_color_stop_t</c>).</summary>
public readonly record struct ColorStop(float Offset, bool IsForeground, Color Color);

/// <summary>How a gradient continues past its color line (<c>hb_paint_extend_t</c>).</summary>
public enum PaintExtend : byte
{
    Pad = 0,
    Repeat = 1,
    Reflect = 2,
}

/// <summary>Group compositing modes (<c>hb_paint_composite_mode_t</c>, from the W3C compositing spec).</summary>
public enum CompositeMode : byte
{
    Clear,
    Src,
    Dest,
    SrcOver,
    DestOver,
    SrcIn,
    DestIn,
    SrcOut,
    DestOut,
    SrcAtop,
    DestAtop,
    Xor,
    Plus,
    Screen,
    Overlay,
    Darken,
    Lighten,
    ColorDodge,
    ColorBurn,
    HardLight,
    SoftLight,
    Difference,
    Exclusion,
    Multiply,
    HslHue,
    HslSaturation,
    HslColor,
    HslLuminosity,
}

/// <summary>Image formats passed to <see cref="IPaintFuncs.Image"/> (<c>HB_PAINT_IMAGE_FORMAT_*</c>).</summary>
public static class PaintImageFormat
{
    /// <summary>PNG data.</summary>
    public static readonly Tag Png = Tag.Create('p', 'n', 'g', ' ');

    /// <summary>An SVG document.</summary>
    public static readonly Tag Svg = Tag.Create('s', 'v', 'g', ' ');

    /// <summary>Raw premultiplied BGRA pixels, rows top to bottom.</summary>
    public static readonly Tag Bgra = Tag.Create('B', 'G', 'R', 'A');
}

/// <summary>
/// The color stops and extend mode of a gradient (<c>hb_color_line_t</c>). The stops are in the
/// font's order (not sorted), with palette colors and variations resolved.
/// </summary>
public readonly ref struct ColorLine(ReadOnlySpan<ColorStop> stops, PaintExtend extend)
{
    public ReadOnlySpan<ColorStop> Stops { get; } = stops;

    public PaintExtend Extend { get; } = extend;

    /// <summary>Copies up to <c>stops.Length</c> stops from <paramref name="start"/>; returns the total count (<c>hb_color_line_get_color_stops</c>).</summary>
    public int GetColorStops(int start, Span<ColorStop> stops, out int count)
    {
        count = Math.Clamp(Stops.Length - start, 0, stops.Length);
        if (count > 0)
        {
            Stops.Slice(start, count).CopyTo(stops);
        }
        return Stops.Length;
    }
}

/// <summary>
/// Paint callbacks (<c>hb_paint_funcs_t</c>). Coordinates are in the font's scaled units, y up.
/// <see cref="Font.PaintGlyph{TPaint}"/> calls these to describe a glyph as transforms, clips,
/// groups and fills; implement it on a struct and pass it by reference to avoid allocations.
/// <para>
/// <see cref="FillGlyph"/>, <see cref="PushGroupFor"/>, <see cref="PushClipPathStart"/> and
/// <see cref="PushClipPathEnd"/> have default implementations that do what HarfBuzz's defaults do: a
/// fill decomposes into <see cref="PushClipGlyph"/>, <see cref="Color(bool, HarfBuzz.Color)"/> and
/// <see cref="PopClip"/>, <see cref="PushGroupFor"/> calls <see cref="PushGroup"/>, and path clips are not
/// supported. COLR calls <see cref="FillGlyph"/> and <see cref="PushGroupFor"/> where HarfBuzz does. On a
/// struct that does not implement them, the decomposition runs on the caller's copy (not a boxed one), so
/// struct state stays consistent.
/// </para>
/// </summary>
public interface IPaintFuncs
{
    /// <summary>Multiplies the current transform by (xx, yx, xy, yy, dx, dy) (<c>push_transform</c>).</summary>
    void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy);

    void PopTransform();

    /// <summary>Paints a color glyph itself (<c>color_glyph</c>); return false to have HarfBuzz paint it.</summary>
    bool ColorGlyph(uint glyph, Font font);

    /// <summary>Clips to the outline of <paramref name="glyph"/> in the current transform.</summary>
    void PushClipGlyph(uint glyph, Font font);

    void PushClipRectangle(float xMin, float yMin, float xMax, float yMax);

    void PopClip();

    /// <summary>Fills the current clip with a solid color (<c>color</c>).</summary>
    void Color(bool isForeground, Color color);

    /// <summary>
    /// Paints an image (<c>image</c>): <paramref name="data"/> in <paramref name="format"/>,
    /// <paramref name="width"/> × <paramref name="height"/> pixels, covering
    /// <paramref name="extents"/> (font units, y up) when given. Return false if not painted.
    /// </summary>
    bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents);

    void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2);

    void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1);

    /// <summary>A sweep (conic) gradient around (x0, y0) between two angles in radians, counter-clockwise.</summary>
    void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle);

    void PushGroup();

    /// <summary>Composites the group pushed last onto what is below with <paramref name="mode"/>.</summary>
    void PopGroup(CompositeMode mode);

    /// <summary>Overrides a palette color (<c>custom_palette_color</c>); return false to use the palette's.</summary>
    bool CustomPaletteColor(uint colorIndex, out Color color);

    /// <summary>
    /// Fills <paramref name="glyph"/>'s outline, in the current transform, with a solid color (<c>fill_glyph</c>).
    /// The default clips to the glyph, fills and unclips, as HarfBuzz's does.
    /// </summary>
    void FillGlyph(uint glyph, Font font, bool isForeground, Color color)
    {
        if (GetType().IsValueType)
        {
            // A boxed copy of a struct: let the caller decompose on its own copy (PaintFuncsExtensions.FillGlyph).
            PaintDefaults.BoxedDefault = true;
            return;
        }
        PushClipGlyph(glyph, font);
        Color(isForeground, color);
        PopClip();
    }

    /// <summary>
    /// Starts a group that will be composited with <paramref name="mode"/> by the matching
    /// <see cref="PopGroup"/> (<c>push_group_for</c>). The default calls <see cref="PushGroup"/>.
    /// </summary>
    void PushGroupFor(CompositeMode mode)
    {
        if (GetType().IsValueType)
        {
            PaintDefaults.BoxedDefault = true;
            return;
        }
        PushGroup();
    }

    /// <summary>
    /// Starts clipping to an arbitrary path (<c>push_clip_path_start</c>): returns a sink to draw the path into,
    /// in the current transform, until <see cref="PushClipPathEnd"/>, after which the clip is in effect until
    /// <see cref="PopClip"/>. Null (the default) when path clips are not supported.
    /// </summary>
    IGlyphOutlineSink? PushClipPathStart() => null;

    /// <summary>Ends the path started by <see cref="PushClipPathStart"/> and pushes it as a clip (<c>push_clip_path_end</c>).</summary>
    void PushClipPathEnd()
    {
    }
}

/// <summary>
/// Lets the default <see cref="IPaintFuncs"/> methods tell the generic callers that they ran on a boxed copy
/// of a struct, which then decompose on the caller's own copy instead.
/// </summary>
internal static class PaintDefaults
{
    [ThreadStatic]
    internal static bool BoxedDefault;
}

/// <summary>Per struct type: whether it leaves <see cref="IPaintFuncs.FillGlyph"/> / <see cref="IPaintFuncs.PushGroupFor"/> to the default.</summary>
internal static class PaintDefaults<TPaint>
    where TPaint : IPaintFuncs
{
    internal static bool FillGlyphIsDefault;
    internal static bool PushGroupForIsDefault;
}

/// <summary>
/// Paint funcs (a class) with a live work budget (<c>get_budget_remaining</c>), which the COLR walk
/// charges in place of its local one.
/// </summary>
internal interface IPaintBudget
{
    ref long PaintBudgetRemaining();
}

/// <summary>An affine transform as HarfBuzz stores it (<c>hb_transform_t</c>): x' = xx·x + xy·y + x0, y' = yx·x + yy·y + y0.</summary>
public readonly record struct PaintTransform(float XX, float YX, float XY, float YY, float X0, float Y0)
{
    public static PaintTransform Identity => new(1, 0, 0, 1, 0, 0);

    /// <summary>this × <paramref name="o"/>: <paramref name="o"/> applies first (<c>hb_transform_t::multiply</c>).</summary>
    public PaintTransform Multiply(in PaintTransform o) => new(
        (XX * o.XX) + (XY * o.YX),
        (YX * o.XX) + (YY * o.YX),
        (XX * o.XY) + (XY * o.YY),
        (YX * o.XY) + (YY * o.YY),
        (XX * o.X0) + (XY * o.Y0) + X0,
        (YX * o.X0) + (YY * o.Y0) + Y0);

    public (float X, float Y) Apply(float x, float y) => ((XX * x) + (XY * y) + X0, (YX * x) + (YY * y) + Y0);

    public float Determinant => (XX * YY) - (XY * YX);

    /// <summary>The inverse, or null when the transform is singular.</summary>
    public PaintTransform? Invert()
    {
        float det = Determinant;
        if (MathF.Abs(det) < 1e-10f)
        {
            return null;
        }
        float inv = 1f / det;
        return new PaintTransform(YY * inv, -YX * inv, -XY * inv, XX * inv, ((XY * Y0) - (YY * X0)) * inv, ((YX * X0) - (XX * Y0)) * inv);
    }

    public static PaintTransform Translation(float x, float y) => new(1, 0, 0, 1, x, y);

    public static PaintTransform Scaling(float sx, float sy) => new(sx, 0, 0, sy, 0, 0);

    public static PaintTransform ScalingAroundCenter(float sx, float sy, float cx, float cy) =>
        new(sx, 0, 0, sy, cx != 0 ? (1 - sx) * cx : 0, cy != 0 ? (1 - sy) * cy : 0);

    public static PaintTransform Rotation(float radians)
    {
        (float s, float c) = MathF.SinCos(radians);
        return new(c, s, -s, c, 0, 0);
    }

    public static PaintTransform RotationAroundCenter(float radians, float cx, float cy)
    {
        (float s, float c) = MathF.SinCos(radians);
        return new(c, s, -s, c, ((1 - c) * cx) + (s * cy), (-s * cx) + ((1 - c) * cy));
    }

    public static PaintTransform Skewing(float skewX, float skewY) =>
        new(1, skewY != 0 ? MathF.Tan(skewY) : 0, skewX != 0 ? MathF.Tan(skewX) : 0, 1, 0, 0);

    public static PaintTransform SkewingAroundCenter(float skewX, float skewY, float cx, float cy)
    {
        skewX = skewX != 0 ? MathF.Tan(skewX) : 0;
        skewY = skewY != 0 ? MathF.Tan(skewY) : 0;
        return new(1, skewY, skewX, 1, cy != 0 ? -skewX * cy : 0, cx != 0 ? -skewY * cx : 0);
    }
}

/// <summary>The push helpers of <c>hb_paint_funcs_t</c> (hb-paint.hh) over any <see cref="IPaintFuncs"/>.</summary>
internal static class PaintFuncsExtensions
{
    public static void PushTransform<TPaint>(ref TPaint p, in PaintTransform t)
        where TPaint : IPaintFuncs =>
        p.PushTransform(t.XX, t.YX, t.XY, t.YY, t.X0, t.Y0);

    public static void PushFontTransform<TPaint>(ref TPaint p, Font font)
        where TPaint : IPaintFuncs
    {
        float upem = font.Face.Upem;
        p.PushTransform(font.XScale / upem, 0, 0, font.YScale / upem, 0, 0);
    }

    public static void PushInverseFontTransform<TPaint>(ref TPaint p, Font font)
        where TPaint : IPaintFuncs
    {
        float upem = font.Face.Upem;
        float xs = font.XScale != 0 ? font.XScale : upem;
        float ys = font.YScale != 0 ? font.YScale : upem;
        p.PushTransform(upem / xs, 0, 0, upem / ys, 0, 0);
    }

    /// <summary><c>fill_glyph</c> on any paint funcs: theirs, or the default decomposition on the caller's copy.</summary>
    public static void FillGlyph<TPaint>(ref TPaint p, uint glyph, Font font, bool isForeground, Color color)
        where TPaint : IPaintFuncs
    {
        if (!typeof(TPaint).IsValueType || !PaintDefaults<TPaint>.FillGlyphIsDefault)
        {
            PaintDefaults.BoxedDefault = false;
            p.FillGlyph(glyph, font, isForeground, color);
            if (!PaintDefaults.BoxedDefault)
            {
                return;
            }
            PaintDefaults.BoxedDefault = false;
            if (typeof(TPaint).IsValueType)
            {
                PaintDefaults<TPaint>.FillGlyphIsDefault = true;
            }
        }
        p.PushClipGlyph(glyph, font);
        p.Color(isForeground, color);
        p.PopClip();
    }

    /// <summary><c>push_group_for</c> on any paint funcs: theirs, or the default <c>push_group</c> on the caller's copy.</summary>
    public static void PushGroupFor<TPaint>(ref TPaint p, CompositeMode mode)
        where TPaint : IPaintFuncs
    {
        if (!typeof(TPaint).IsValueType || !PaintDefaults<TPaint>.PushGroupForIsDefault)
        {
            PaintDefaults.BoxedDefault = false;
            p.PushGroupFor(mode);
            if (!PaintDefaults.BoxedDefault)
            {
                return;
            }
            PaintDefaults.BoxedDefault = false;
            if (typeof(TPaint).IsValueType)
            {
                PaintDefaults<TPaint>.PushGroupForIsDefault = true;
            }
        }
        p.PushGroup();
    }
}
