using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using HarfBuzz.Raster.Hinting;

namespace HarfBuzz.Raster;

/// <summary>
/// Integer pixel bounds of a rasterized glyph relative to its origin (the pen position on the
/// baseline), with y pointing down: <see cref="Y"/> is negative for glyphs above the baseline.
/// </summary>
public readonly record struct RasterBounds(int X, int Y, int Width, int Height)
{
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public int Right => X + Width;

    public int Bottom => Y + Height;
}

/// <summary>
/// Rasterizes glyph outlines to 8-bit alpha masks. The glyph is scaled to
/// <c>pixelSize</c> pixels per em (font size × scale factor) and shifted right/down by a
/// subpixel offset in [0, 1). Outlines are not hinted unless <see cref="GlyphHinting.Smooth"/> is requested
/// (hinted like swash, see <see cref="GlyphHinter"/>). Instances reuse their scratch buffers and are not
/// thread-safe; use <see cref="Shared"/> for a per-thread instance.
/// </summary>
public sealed class GlyphRasterizer : IDisposable
{
    [ThreadStatic]
    private static GlyphRasterizer? t_shared;

    private readonly CoverageRasterizer _coverage = new();
    private GlyphHinter? _hinter;

    /// <summary>The hinter used for <see cref="GlyphHinting.Smooth"/> (created on first use).</summary>
    public GlyphHinter Hinter => _hinter ??= new GlyphHinter();

    /// <summary>A rasterizer owned by the current thread.</summary>
    public static GlyphRasterizer Shared => t_shared ??= new GlyphRasterizer();

    private static OutlineTransform DeviceTransform(FontFace face, float pixelSize, Vector2 offset, float dx, float dy)
    {
        float s = pixelSize / face.UnitsPerEm;
        return new OutlineTransform(s, 0, 0, -s, offset.X + dx, offset.Y + dy);
    }

    /// <summary>Computes the pixel bounds of the glyph's coverage. Empty for blank glyphs.</summary>
    public RasterBounds GetRasterBounds(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset) =>
        GetRasterBounds(face, glyph, pixelSize, subpixelOffset, GlyphHinting.None);

    /// <summary>Computes the pixel bounds of the glyph's coverage with the given hinting. Empty for blank glyphs.</summary>
    public RasterBounds GetRasterBounds(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, GlyphHinting hinting)
    {
        ArgumentNullException.ThrowIfNull(face);
        CurveBounds sink;
        if (TryGetHintedOutline(face, glyph, pixelSize, hinting, out HintedOutline? outline))
        {
            sink = new CurveBounds(PixelTransform(subpixelOffset, 0, 0));
            outline.Emit(ref sink);
        }
        else
        {
            if (outline is not null)
            {
                return default;
            }
            sink = new CurveBounds(DeviceTransform(face, pixelSize, subpixelOffset, 0, 0));
            if (!face.GetGlyphOutline(glyph, ref sink))
            {
                return default;
            }
        }
        if (!sink.Any || sink.Max.X <= sink.Min.X || sink.Max.Y <= sink.Min.Y)
        {
            return default;
        }
        int left = (int)MathF.Floor(sink.Min.X);
        int top = (int)MathF.Floor(sink.Min.Y);
        int right = (int)MathF.Ceiling(sink.Max.X);
        int bottom = (int)MathF.Ceiling(sink.Max.Y);
        return new RasterBounds(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Renders the glyph's coverage for <paramref name="bounds"/> (normally from
    /// <see cref="GetRasterBounds"/>) into <paramref name="destination"/>, one byte per pixel with
    /// rows <paramref name="stride"/> bytes apart. Returns false when the glyph has no outline.
    /// </summary>
    public bool Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, RasterBounds bounds, Span<byte> destination, int stride) =>
        Rasterize(face, glyph, pixelSize, subpixelOffset, GlyphHinting.None, bounds, destination, stride);

    /// <summary>As <see cref="Rasterize(FontFace, GlyphId, float, Vector2, RasterBounds, Span{byte}, int)"/>, with the given hinting.</summary>
    public bool Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, GlyphHinting hinting, RasterBounds bounds, Span<byte> destination, int stride)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (bounds.IsEmpty)
        {
            return false;
        }
        _coverage.Reset(bounds.Width, bounds.Height);
        bool ok;
        FlatteningSink<CoverageLines> sink;
        if (TryGetHintedOutline(face, glyph, pixelSize, hinting, out HintedOutline? outline))
        {
            sink = new FlatteningSink<CoverageLines>(new CoverageLines(_coverage), PixelTransform(subpixelOffset, -bounds.X, -bounds.Y));
            outline.Emit(ref sink);
            ok = true;
        }
        else if (outline is not null)
        {
            sink = default;
            ok = false;
        }
        else
        {
            sink = new FlatteningSink<CoverageLines>(new CoverageLines(_coverage), DeviceTransform(face, pixelSize, subpixelOffset, -bounds.X, -bounds.Y));
            ok = face.GetGlyphOutline(glyph, ref sink);
        }
        sink.Close();
        _coverage.Resolve(destination, stride);
        return ok;
    }

    /// <summary>Convenience overload that allocates a tightly packed mask.</summary>
    public byte[] Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, out RasterBounds bounds) =>
        Rasterize(face, glyph, pixelSize, subpixelOffset, GlyphHinting.None, out bounds);

    /// <summary>Convenience overload that allocates a tightly packed mask.</summary>
    public byte[] Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, GlyphHinting hinting, out RasterBounds bounds)
    {
        bounds = GetRasterBounds(face, glyph, pixelSize, subpixelOffset, hinting);
        if (bounds.IsEmpty)
        {
            return [];
        }
        var mask = new byte[bounds.Width * bounds.Height];
        Rasterize(face, glyph, pixelSize, subpixelOffset, hinting, bounds, mask, bounds.Width);
        return mask;
    }

    /// <summary>Pixel outlines (y up) to device space (y down), shifted by the subpixel offset and the canvas origin.</summary>
    private static OutlineTransform PixelTransform(Vector2 offset, float dx, float dy) => new(1, 0, 0, -1, offset.X + dx, offset.Y + dy);

    /// <summary>
    /// Gets the hinted outline when <paramref name="hinting"/> asks for it and the hinter supports the face. Returns
    /// false with a null <paramref name="outline"/> when the unhinted path applies, and false with an outline when the
    /// hinter has no outline for the glyph.
    /// </summary>
    private bool TryGetHintedOutline(FontFace face, GlyphId glyph, float pixelSize, GlyphHinting hinting, [NotNullWhen(true)] out HintedOutline? outline)
    {
        outline = null;
        if (hinting == GlyphHinting.None || !GlyphHinter.Supports(face))
        {
            return false;
        }
        return Hinter.TryGetOutline(face, glyph, pixelSize, out outline);
    }

    public void Dispose() => _coverage.Dispose();
}
