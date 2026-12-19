// Port of swash 0.2.10 scale/mod.rs (Render's Source::ColorOutline path with hinting: COLRv0 layers scaled
// through the hinting instance, the image placement from the layers' point bounds) and scale/bitmap/mod.rs
// (blit), with scale/color.rs (ColorProxy::layers) and palette.rs (ColorPalette::get) for the layer colors.
using System.Numerics;
using HarfBuzz.Raster.Hinting;
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster;

public sealed partial class ColorGlyphRasterizer
{
    private GlyphHinter? _hinter;
    private byte[] _layerMask = [];

    /// <summary>The hinter used for <see cref="GlyphHinting.Smooth"/> COLRv0 layers (created on first use).</summary>
    private GlyphHinter Hinter => _hinter ??= new GlyphHinter();

    /// <summary>
    /// The device pixel bounds of the glyph's paint with the given hinting. With <see cref="GlyphHinting.Smooth"/>, a
    /// COLRv0 glyph is drawn as swash's <c>Source::ColorOutline</c> draws it with <c>hint(true)</c> (what GPUI does for
    /// emoji): its layers are hinted, and the bounds are those swash places the image at (from the layers' points,
    /// including control points). Other glyphs, and hinting none, are as <see cref="GetRasterBounds(FontFace, GlyphId, float, Vector2, ReadOnlySpan{Variation})"/>.
    /// </summary>
    public RasterBounds GetRasterBounds(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, GlyphHinting hinting, ReadOnlySpan<Variation> variations = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (hinting == GlyphHinting.Smooth && TryGetHintedLayerBounds(face, glyph, pixelSize, subpixelOffset, out RasterBounds bounds))
        {
            return bounds;
        }
        return GetRasterBounds(face, glyph, pixelSize, subpixelOffset, variations);
    }

    /// <summary>
    /// Paints the glyph with the given hinting (see <see cref="GetRasterBounds(FontFace, GlyphId, float, Vector2, GlyphHinting, ReadOnlySpan{Variation})"/>).
    /// Hinted COLRv0 layers are rendered as coverage masks and blended like swash's <c>blit</c>; layers without a
    /// palette color use <paramref name="foreground"/> (swash's default is opaque gray 128).
    /// </summary>
    public bool Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, GlyphHinting hinting, RasterBounds bounds, Span<byte> destination, int stride,
        uint palette = 0, Color foreground = default, ReadOnlySpan<Variation> variations = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (hinting == GlyphHinting.Smooth && !bounds.IsEmpty && TryGetHintedLayerBounds(face, glyph, pixelSize, subpixelOffset, out _))
        {
            return RasterizeHintedLayers(face, glyph, pixelSize, subpixelOffset, bounds, destination, stride, palette, foreground == default ? Color.Black : foreground);
        }
        return Rasterize(face, glyph, pixelSize, subpixelOffset, bounds, destination, stride, palette, foreground, variations);
    }

    /// <summary>
    /// swash's <c>ColorProxy::layers</c>: the glyph's COLRv0 base record (with COLR and CPAL present), as the offset of
    /// its first layer record and the layer count.
    /// </summary>
    private static bool TryGetV0Layers(FontFace face, GlyphId glyph, out ReadOnlySpan<byte> colr, out int first, out int count)
    {
        first = count = 0;
        Face hb = face.HbFont.Face;
        colr = hb.Table(OT.OtTags.Colr);
        if (colr.IsEmpty || hb.Table(OT.OtTags.Cpal).IsEmpty || colr.Length < 14)
        {
            return false;
        }
        int records = U16(colr, 2);
        uint baseOffset = U32(colr, 4);
        int lo = 0, hi = records;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            long rec = baseOffset + (mid * 6L);
            if (rec + 6 > colr.Length)
            {
                return false;
            }
            int id = U16(colr, (int)rec);
            if (glyph.Value < id)
            {
                hi = mid;
            }
            else if (glyph.Value > id)
            {
                lo = mid + 1;
            }
            else
            {
                long offset = U32(colr, 8) + (U16(colr, (int)rec + 2) * 4L);
                count = U16(colr, (int)rec + 4);
                if (offset + (count * 4L) > colr.Length)
                {
                    // Layers::get fails for a record out of bounds: swash then does not draw the color outline.
                    return false;
                }
                first = (int)offset;
                return true;
            }
        }
        return false;
    }

    /// <summary>The COLRv0 layers swash draws for <paramref name="glyph"/>: (glyph, palette index or -1), or null (for tests).</summary>
    internal static (ushort Glyph, int ColorIndex)[]? V0Layers(FontFace face, GlyphId glyph)
    {
        if (!TryGetV0Layers(face, glyph, out ReadOnlySpan<byte> colr, out int first, out int count))
        {
            return null;
        }
        var layers = new (ushort, int)[count];
        for (int i = 0; i < count; i++)
        {
            int color = U16(colr, first + (i * 4) + 2);
            layers[i] = (U16(colr, first + (i * 4)), color == 0xFFFF ? -1 : color);
        }
        return layers;
    }

    /// <summary>
    /// swash's placement of a color outline image: x from the floor of the points' minimum, y from the ceiling of the
    /// minimum (y up), and the ceilings of the points' width and height.
    /// </summary>
    private bool TryGetHintedLayerBounds(FontFace face, GlyphId glyph, float pixelSize, Vector2 offset, out RasterBounds bounds)
    {
        bounds = default;
        if (!GlyphHinter.Supports(face) || !TryGetV0Layers(face, glyph, out ReadOnlySpan<byte> colr, out int first, out int count))
        {
            return false;
        }
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            var layerGlyph = new GlyphId(U16(colr, first + (i * 4)));
            if (!Hinter.TryGetOutline(face, layerGlyph, pixelSize, out HintedOutline outline))
            {
                return false;
            }
            ReadOnlySpan<float> c = outline.Coordinates;
            for (int k = 0; k + 1 < c.Length; k += 2)
            {
                minX = MathF.Min(minX, c[k]);
                maxX = MathF.Max(maxX, c[k]);
                minY = MathF.Min(minY, c[k + 1]);
                maxY = MathF.Max(maxY, c[k + 1]);
                any = true;
            }
        }
        if (!any)
        {
            // zeno's Bounds of no points is empty: swash makes an empty image.
            return true;
        }
        // The subpixel offset is y down here (as GlyphRasterizer applies it), swash's is y up.
        int baseX = (int)MathF.Floor(minX + offset.X);
        int baseY = (int)MathF.Ceiling(minY - offset.Y);
        int width = (int)MathF.Ceiling(maxX - minX);
        int height = (int)MathF.Ceiling(maxY - minY);
        if (width <= 0 || height <= 0 || (long)width * height > 4096L * 4096)
        {
            return true;
        }
        bounds = new RasterBounds(baseX, -(height + baseY), width, height);
        return true;
    }

    private bool RasterizeHintedLayers(FontFace face, GlyphId glyph, float pixelSize, Vector2 offset, RasterBounds bounds, Span<byte> destination, int stride, uint palette, Color foreground)
    {
        if (!TryGetV0Layers(face, glyph, out ReadOnlySpan<byte> colr, out int first, out int count))
        {
            return false;
        }
        for (int y = 0; y < bounds.Height; y++)
        {
            destination.Slice(y * stride, bounds.Width * 4).Clear();
        }
        ReadOnlySpan<byte> cpal = face.HbFont.Face.Table(OT.OtTags.Cpal);
        Span<byte> color = stackalloc byte[4];
        for (int i = 0; i < count; i++)
        {
            var layerGlyph = new GlyphId(U16(colr, first + (i * 4)));
            int colorIndex = U16(colr, first + (i * 4) + 2);
            if (!Hinter.TryGetOutline(face, layerGlyph, pixelSize, out HintedOutline outline))
            {
                return false;
            }
            // The layer's mask, placed as GlyphRasterizer places a hinted glyph (zeno's Mask placement).
            var sinkBounds = new CurveBounds(new OutlineTransform(1, 0, 0, -1, offset.X, offset.Y));
            outline.Emit(ref sinkBounds);
            if (!sinkBounds.Any || sinkBounds.Max.X <= sinkBounds.Min.X || sinkBounds.Max.Y <= sinkBounds.Min.Y)
            {
                continue;
            }
            int left = (int)MathF.Floor(sinkBounds.Min.X), top = (int)MathF.Floor(sinkBounds.Min.Y);
            int width = (int)MathF.Ceiling(sinkBounds.Max.X) - left, height = (int)MathF.Ceiling(sinkBounds.Max.Y) - top;
            if ((long)width * height > 4096L * 4096)
            {
                return false;
            }
            if (_layerMask.Length < width * height)
            {
                _layerMask = new byte[Math.Max(width * height, _layerMask.Length * 2)];
            }
            Span<byte> mask = _layerMask.AsSpan(0, width * height);
            _coverage.Reset(width, height);
            var sink = new FlatteningSink<CoverageLines>(new CoverageLines(_coverage), new OutlineTransform(1, 0, 0, -1, offset.X - left, offset.Y - top));
            outline.Emit(ref sink);
            sink.Close();
            _coverage.Resolve(mask, width);
            LayerColor(cpal, palette, colorIndex, foreground, color);
            Blit(mask, width, height, left - bounds.X, top - bounds.Y, color, destination, stride, bounds.Width, bounds.Height);
        }
        return true;
    }

    /// <summary>
    /// The layer color as BGRA: swash's <c>ColorPalette::get</c> (transparent for an index past the palette) for a
    /// palette index, the foreground for 0xFFFF or when the font has no such palette.
    /// </summary>
    private static void LayerColor(ReadOnlySpan<byte> cpal, uint palette, int colorIndex, Color foreground, Span<byte> bgra)
    {
        int numPalettes = cpal.Length >= 6 ? U16(cpal, 4) : 0;
        if (colorIndex == 0xFFFF || cpal.Length < 12 || palette >= numPalettes || 12 + ((palette + 1) * 2) > cpal.Length)
        {
            bgra[0] = foreground.Blue;
            bgra[1] = foreground.Green;
            bgra[2] = foreground.Red;
            bgra[3] = foreground.Alpha;
            return;
        }
        int entries = U16(cpal, 2);
        if (colorIndex >= entries)
        {
            bgra.Clear();
            return;
        }
        long at = U32(cpal, 8) + ((U16(cpal, 12 + ((int)palette * 2)) + colorIndex) * 4L);
        for (int k = 0; k < 4; k++)
        {
            bgra[k] = at + k < cpal.Length ? cpal[(int)(at + k)] : (byte)0;
        }
    }

    /// <summary>swash's <c>bitmap::blit</c>: source-over of a coverage mask in one color, in 8-bit arithmetic.</summary>
    private static void Blit(ReadOnlySpan<byte> mask, int maskWidth, int maskHeight, int x, int y, ReadOnlySpan<byte> color, Span<byte> target, int stride, int targetWidth, int targetHeight)
    {
        if (maskWidth == 0 || maskHeight == 0 || targetWidth == 0 || targetHeight == 0)
        {
            return;
        }
        int sourceX = x < 0 ? -x : 0, sourceY = y < 0 ? -y : 0;
        if (sourceX >= maskWidth || sourceY >= maskHeight)
        {
            return;
        }
        int destX = x < 0 ? 0 : x, destY = y < 0 ? 0 : y;
        if (destX >= targetWidth || destY >= targetHeight)
        {
            return;
        }
        int endX = Math.Min(maskWidth, targetWidth - destX + sourceX);
        int endY = Math.Min(maskHeight, targetHeight - destY + sourceY);
        uint colorA = color[3];
        int dy = destY;
        for (int sy = sourceY; sy < endY; sy++, dy++)
        {
            ReadOnlySpan<byte> src = mask.Slice(sy * maskWidth);
            Span<byte> dst = target.Slice(dy * stride);
            int dx = destX * 4;
            for (int sx = sourceX; sx < endX; sx++, dx += 4)
            {
                uint a = (src[sx] * colorA) >> 8;
                if (a >= 255)
                {
                    dst[dx] = color[0];
                    dst[dx + 1] = color[1];
                    dst[dx + 2] = color[2];
                    dst[dx + 3] = 255;
                }
                else if (a != 0)
                {
                    uint inverse = 255 - a;
                    for (int k = 0; k < 3; k++)
                    {
                        dst[dx + k] = (byte)(((inverse * dst[dx + k]) + (a * color[k])) >> 8);
                    }
                    dst[dx + 3] = (byte)(((inverse * dst[dx + 3]) + (a * 255)) >> 8);
                }
            }
        }
    }
}
