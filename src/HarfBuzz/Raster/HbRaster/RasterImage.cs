// Port of hb-raster-image.{hh,cc} and the pixel helpers of hb-raster.hh: hb_raster_image_t, the
// pixel artifact of hb-raster (A8 masks and premultiplied BGRA32 color images, rows bottom to top),
// its PNG (de)serialization and the per-pixel compositing of every hb_paint_composite_mode_t.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace HarfBuzz.Raster;

/// <summary>Pixel formats of <see cref="RasterImage"/> (<c>hb_raster_format_t</c>).</summary>
public enum RasterFormat
{
    /// <summary>One byte of coverage a pixel.</summary>
    A8 = 0,

    /// <summary>Premultiplied B, G, R, A bytes a pixel.</summary>
    Bgra32 = 1,
}

/// <summary>
/// The pixel rectangle of an image (<c>hb_raster_extents_t</c>): its origin (the left and bottom
/// pixel edges), size, and row stride in bytes (0 to have it computed).
/// </summary>
public record struct RasterExtents(int XOrigin, int YOrigin, uint Width, uint Height, uint Stride);

/// <summary>A box of pixels in an image (<c>hb_raster_box_t</c>).</summary>
internal struct RasterBox(uint x0, uint y0, uint x1, uint y1)
{
    public uint X0 = x0, Y0 = y0, X1 = x1, Y1 = y1;

    public readonly bool IsEmpty => X0 >= X1 || Y0 >= Y1;

    public readonly long Area => IsEmpty ? 0 : (long)(X1 - X0) * (Y1 - Y0);

    public void Add(in RasterBox o)
    {
        if (o.IsEmpty)
        {
            return;
        }
        if (IsEmpty)
        {
            this = o;
            return;
        }
        X0 = Math.Min(X0, o.X0);
        Y0 = Math.Min(Y0, o.Y0);
        X1 = Math.Max(X1, o.X1);
        Y1 = Math.Max(Y1, o.Y1);
    }
}

/// <summary>
/// A raster image (<c>hb_raster_image_t</c>): what <see cref="RasterDraw.Render"/> and
/// <see cref="RasterPaint.Render"/> produce. Rows are stored bottom to top.
/// </summary>
public sealed class RasterImage
{
    /// <summary><c>HB_RASTER_MAX_BUFFER_SIZE</c>.</summary>
    internal const long MaxBufferSize = 1L << 30;

    internal byte[] _buffer = [];
    internal int _length;
    internal RasterExtents _extents;
    internal RasterFormat _format = RasterFormat.A8;

    /// <summary>What raster paint has painted on a surface since clearing it (see hb-raster-image.hh).</summary>
    internal RasterBox Painted;

    /// <summary><c>hb_raster_image_create_or_fail</c>.</summary>
    public static RasterImage? CreateOrFail() => new();

    /// <summary><c>hb_raster_image_get_buffer</c>: the pixels, <see cref="Extents"/>.Stride bytes a row, bottom row first.</summary>
    public ReadOnlySpan<byte> Buffer => _buffer.AsSpan(0, _length);

    internal Span<byte> WritableBuffer => _buffer.AsSpan(0, _length);

    /// <summary><c>hb_raster_image_get_extents</c>.</summary>
    public RasterExtents Extents => _extents;

    /// <summary><c>hb_raster_image_get_format</c>.</summary>
    public RasterFormat Format => _format;

    /// <summary>Bytes reserved for the pixels (<c>buffer.allocated</c>).</summary>
    internal int Capacity => _buffer.Length;

    internal static uint BytesPerPixel(RasterFormat format) => format == RasterFormat.Bgra32 ? 4u : 1u;

    /// <summary>
    /// <c>hb_raster_image_configure</c>: sets the format and extents, reallocating at most once, without
    /// clearing the pixels; null extents release the buffer. False if the buffer would be too large.
    /// </summary>
    public bool Configure(RasterFormat format, RasterExtents? extents)
    {
        if (extents is not { } e)
        {
            _extents = default;
            _buffer = [];
            _length = 0;
            return true;
        }
        return ConfigureCore(format, e);
    }

    internal bool ConfigureCore(RasterFormat format, RasterExtents extents)
    {
        if (format is not RasterFormat.A8 and not RasterFormat.Bgra32)
        {
            format = RasterFormat.A8;
        }
        uint bpp = BytesPerPixel(format);
        if (extents.Width > uint.MaxValue / bpp)
        {
            return false;
        }
        uint minStride = extents.Width * bpp;
        if (extents.Stride == 0 || extents.Stride < minStride)
        {
            extents.Stride = minStride;
        }
        ulong size = (ulong)extents.Stride * extents.Height;
        if (size > (ulong)MaxBufferSize)
        {
            return false;
        }
        Reserve((int)size, exact: false);
        _length = (int)size;
        _format = format;
        _extents = extents;
        return true;
    }

    /// <summary>Makes room for <paramref name="size"/> bytes, growing the way <c>hb_vector_t</c> does.</summary>
    internal void Reserve(int size, bool exact)
    {
        if (size <= _buffer.Length)
        {
            return;
        }
        int newSize = size;
        if (!exact)
        {
            // hb_vector_t::alloc: new_allocated += (new_allocated >> 1) + 8 until it fits.
            long a = _buffer.Length;
            while (a < size)
            {
                a += (a >> 1) + 8;
            }
            newSize = (int)Math.Min(a, int.MaxValue);
        }
        byte[] b = GC.AllocateUninitializedArray<byte>(newSize);
        _buffer.AsSpan(0, _length).CopyTo(b);
        _buffer = b;
    }

    /// <summary><c>hb_raster_image_clear</c>: zeroes the pixels.</summary>
    public void Clear()
    {
        _buffer.AsSpan(0, _length).Clear();
        Painted = default;
    }

    /// <summary>Clears what raster paint noted as painted (<c>clear_painted</c>).</summary>
    internal void ClearPainted()
    {
        if (Painted.X0 == 0 && Painted.Y0 == 0 && Painted.X1 >= _extents.Width && Painted.Y1 >= _extents.Height)
        {
            Clear();
            return;
        }
        uint x1 = Math.Min(Painted.X1, _extents.Width);
        uint y1 = Math.Min(Painted.Y1, _extents.Height);
        if (Painted.X0 < x1)
        {
            uint bpp = BytesPerPixel(_format);
            for (uint y = Painted.Y0; y < y1; y++)
            {
                _buffer.AsSpan((int)((y * _extents.Stride) + (Painted.X0 * bpp)), (int)((x1 - Painted.X0) * bpp)).Clear();
            }
        }
        Painted = default;
    }

    /// <summary>
    /// <c>hb_raster_image_deserialize_from_png_or_fail</c>: replaces the image with a decoded PNG as
    /// <see cref="RasterFormat.Bgra32"/> at origin (0, 0); on failure the image is left unchanged.
    /// </summary>
    public bool TryDeserializeFromPng(ReadOnlySpan<byte> png) => DeserializeFromPng(png, int.MaxValue);

    internal bool DeserializeFromPng(ReadOnlySpan<byte> png, uint maxDimension)
    {
        if (png.IsEmpty || !PngCodec.TryDecodeRgba(png, maxDimension, out byte[] rgba, out uint w, out uint h))
        {
            return false;
        }
        if ((ulong)w * 4 * h > (ulong)MaxBufferSize)
        {
            return false;
        }
        var decoded = new RasterImage();
        if (!decoded.ConfigureCore(RasterFormat.Bgra32, new RasterExtents(0, 0, w, h, 0)))
        {
            return false;
        }
        Span<byte> dstAll = decoded.WritableBuffer;
        int rowBytes = (int)(w * 4);
        for (int y = 0; y < h; y++)
        {
            Span<byte> dst = dstAll.Slice((int)(((int)h - 1 - y) * decoded._extents.Stride), rowBytes);
            ReadOnlySpan<byte> src = rgba.AsSpan(y * rowBytes, rowBytes);
            for (int x = 0; x < w; x++)
            {
                byte r = src[4 * x], g = src[(4 * x) + 1], b = src[(4 * x) + 2], a = src[(4 * x) + 3];
                uint px = RasterPixel.Div255((uint)(b * a))
                    | ((uint)RasterPixel.Div255((uint)(g * a)) << 8)
                    | ((uint)RasterPixel.Div255((uint)(r * a)) << 16)
                    | ((uint)a << 24);
                BinaryPrimitives.WriteUInt32LittleEndian(dst[(x * 4)..], px);
            }
        }
        (_buffer, decoded._buffer) = (decoded._buffer, _buffer);
        (_length, decoded._length) = (decoded._length, _length);
        _extents = decoded._extents;
        _format = decoded._format;
        return true;
    }

    /// <summary>
    /// <c>hb_raster_image_serialize_to_png_or_fail</c>: a PNG of a <see cref="RasterFormat.Bgra32"/> image,
    /// or null. Pixels are unpremultiplied as HarfBuzz does; the compressed bytes differ from libpng's.
    /// </summary>
    public byte[]? SerializeToPngOrFail()
    {
        if (_format != RasterFormat.Bgra32 || _extents.Width == 0 || _extents.Height == 0)
        {
            return null;
        }
        uint w = _extents.Width, h = _extents.Height;
        ulong rowBytes = (ulong)w * 4;
        if (rowBytes * h > int.MaxValue)
        {
            return null;
        }
        byte[] rgba = new byte[rowBytes * h];
        for (uint y = 0; y < h; y++)
        {
            Span<byte> dst = rgba.AsSpan((int)(y * rowBytes), (int)rowBytes);
            ReadOnlySpan<byte> src = _buffer.AsSpan((int)((h - 1 - y) * _extents.Stride), (int)rowBytes);
            for (int x = 0; x < w; x++)
            {
                uint px = BinaryPrimitives.ReadUInt32LittleEndian(src[(x * 4)..]);
                uint b = px & 0xFF, g = (px >> 8) & 0xFF, r = (px >> 16) & 0xFF, a = px >> 24;
                dst[(4 * x) + 3] = (byte)a;
                if (a != 0)
                {
                    dst[4 * x] = (byte)Math.Min(255u, ((r * 255u) + (a / 2u)) / a);
                    dst[(4 * x) + 1] = (byte)Math.Min(255u, ((g * 255u) + (a / 2u)) / a);
                    dst[(4 * x) + 2] = (byte)Math.Min(255u, ((b * 255u) + (a / 2u)) / a);
                }
                else
                {
                    dst[4 * x] = dst[(4 * x) + 1] = dst[(4 * x) + 2] = 0;
                }
            }
        }
        return PngCodec.EncodeRgba(rgba, w, h);
    }

    /// <summary><c>composite_from</c>: composites <paramref name="src"/> (same layout) onto this image within <paramref name="box"/>.</summary>
    internal void CompositeFrom(RasterImage src, CompositeMode mode, in RasterBox box)
    {
        uint stride = _extents.Stride;
        uint x1 = Math.Min(box.X1, _extents.Width);
        uint y1 = Math.Min(box.Y1, _extents.Height);
        for (uint y = box.Y0; y < y1; y++)
        {
            Span<uint> dp = RasterPixel.Row(_buffer, (int)(y * stride), (int)_extents.Width);
            ReadOnlySpan<uint> sp = RasterPixel.Row(src._buffer, (int)(y * stride), (int)_extents.Width);
            for (uint x = box.X0; x < x1; x++)
            {
                dp[(int)x] = RasterPixel.Store(RasterComposite.CompositePixel(RasterPixel.Load(sp[(int)x]), RasterPixel.Load(dp[(int)x]), mode));
            }
        }
    }
}

/// <summary>The pixel helpers of hb-raster.hh (<c>hb_raster_div255</c>, <c>hb_raster_src_over</c>, ...).</summary>
internal static class RasterPixel
{
    /// <summary><c>hb_raster_div255</c>: the fast approximation <c>(a + 255) &gt;&gt; 8</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte Div255(uint a) => (byte)((a + 255) >> 8);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Pack(uint b, uint g, uint r, uint a) => (b & 0xFF) | ((g & 0xFF) << 8) | ((r & 0xFF) << 16) | (a << 24);

    /// <summary>Pixels are BGRA bytes in memory (<c>hb_raster_pixel_t</c>); arithmetic uses alpha in the high byte.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Load(uint memory) => BitConverter.IsLittleEndian ? memory : BinaryPrimitives.ReverseEndianness(memory);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Store(uint value) => BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);

    /// <summary>A row of pixels of a byte buffer (stride need not be a multiple of 4).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<uint> Row(byte[] buffer, int offset, int width) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(buffer.AsSpan(offset, width * 4));

    /// <summary><c>hb_raster_src_over</c>: premultiplied source over premultiplied destination.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint SrcOver(uint src, uint dst)
    {
        uint sa = src >> 24;
        if (sa == 255)
        {
            return src;
        }
        if (sa == 0)
        {
            return dst;
        }
        uint invSa = 255 - sa;
        uint rb = (byte)(Div255((dst & 0xFF) * invSa) + (src & 0xFF));
        uint rg = (byte)(Div255(((dst >> 8) & 0xFF) * invSa) + ((src >> 8) & 0xFF));
        uint rr = (byte)(Div255(((dst >> 16) & 0xFF) * invSa) + ((src >> 16) & 0xFF));
        uint ra = (byte)(Div255(((dst >> 24) & 0xFF) * invSa) + sa);
        return rb | (rg << 8) | (rr << 16) | (ra << 24);
    }

    /// <summary><c>hb_raster_alpha_mul</c>: a premultiplied pixel scaled by alpha in [0, 255].</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint AlphaMul(uint px, uint a)
    {
        if (a == 255)
        {
            return px;
        }
        if (a == 0)
        {
            return 0;
        }
        uint rb = Div255((px & 0xFF) * a);
        uint rg = Div255(((px >> 8) & 0xFF) * a);
        uint rr = Div255(((px >> 16) & 0xFF) * a);
        uint ra = Div255(((px >> 24) & 0xFF) * a);
        return rb | (rg << 8) | (rr << 16) | (ra << 24);
    }
}

/// <summary>The compositing of hb-raster-image.cc (<c>composite_pixel</c> and the blend modes).</summary>
internal static class RasterComposite
{
    private static void Unpack(uint px, out float r, out float g, out float b, out float a)
    {
        b = (px & 0xFF) / 255f;
        g = ((px >> 8) & 0xFF) / 255f;
        r = ((px >> 16) & 0xFF) / 255f;
        a = (px >> 24) / 255f;
    }

    private static uint PackFloat(float r, float g, float b, float a) => RasterPixel.Pack(
        (byte)(uint)((HbFloat.Clamp(b, 0f, 1f) * 255f) + 0.5f),
        (byte)(uint)((HbFloat.Clamp(g, 0f, 1f) * 255f) + 0.5f),
        (byte)(uint)((HbFloat.Clamp(r, 0f, 1f) * 255f) + 0.5f),
        (byte)(uint)((HbFloat.Clamp(a, 0f, 1f) * 255f) + 0.5f));

    private static float Blend(CompositeMode mode, float sc, float dc)
    {
        switch (mode)
        {
            case CompositeMode.Multiply:
                return sc * dc;
            case CompositeMode.Screen:
                return sc + dc - (sc * dc);
            case CompositeMode.Overlay:
                return dc <= 0.5f ? 2f * sc * dc : 1f - (2f * (1f - sc) * (1f - dc));
            case CompositeMode.Darken:
                return HbFloat.Min(sc, dc);
            case CompositeMode.Lighten:
                return HbFloat.Max(sc, dc);
            case CompositeMode.ColorDodge:
                if (dc <= 0f)
                {
                    return 0f;
                }
                if (sc >= 1f)
                {
                    return 1f;
                }
                return HbFloat.Min(1f, dc / (1f - sc));
            case CompositeMode.ColorBurn:
                if (dc >= 1f)
                {
                    return 1f;
                }
                if (sc <= 0f)
                {
                    return 0f;
                }
                return 1f - HbFloat.Min(1f, (1f - dc) / sc);
            case CompositeMode.HardLight:
                return sc <= 0.5f ? 2f * sc * dc : 1f - (2f * (1f - sc) * (1f - dc));
            case CompositeMode.SoftLight:
            {
                if (sc <= 0.5f)
                {
                    return dc - ((1f - (2f * sc)) * dc * (1f - dc));
                }
                float d = (dc <= 0.25f) ? ((((16f * dc) - 12f) * dc) + 4f) * dc : MathF.Sqrt(dc);
                return dc + (((2f * sc) - 1f) * (d - dc));
            }
            case CompositeMode.Difference:
                return MathF.Abs(sc - dc);
            default: // Exclusion
                return sc + dc - (2f * sc * dc);
        }
    }

    private static uint SeparableBlend(uint src, uint dst, CompositeMode mode)
    {
        Unpack(src, out float sr, out float sg, out float sb, out float sa);
        Unpack(dst, out float dr, out float dg, out float db, out float da);
        float usr = sa > 0f ? sr / sa : 0f;
        float usg = sa > 0f ? sg / sa : 0f;
        float usb = sa > 0f ? sb / sa : 0f;
        float udr = da > 0f ? dr / da : 0f;
        float udg = da > 0f ? dg / da : 0f;
        float udb = da > 0f ? db / da : 0f;
        float br = Blend(mode, usr, udr);
        float bg = Blend(mode, usg, udg);
        float bb = Blend(mode, usb, udb);
        return Mix(sa, da, usr, usg, usb, udr, udg, udb, br, bg, bb);
    }

    private static uint Mix(float sa, float da, float usr, float usg, float usb, float udr, float udg, float udb, float br, float bg, float bb)
    {
        float ra = sa + da - (sa * da);
        float rr = (sa * da * br) + (sa * (1f - da) * usr) + ((1f - sa) * da * udr);
        float rg = (sa * da * bg) + (sa * (1f - da) * usg) + ((1f - sa) * da * udg);
        float rb = (sa * da * bb) + (sa * (1f - da) * usb) + ((1f - sa) * da * udb);
        return PackFloat(rr, rg, rb, ra);
    }

    private static float Lum(float r, float g, float b) => (0.3f * r) + (0.59f * g) + (0.11f * b);

    private static float Sat(float r, float g, float b) => HbFloat.Max(HbFloat.Max(r, g), b) - HbFloat.Min(HbFloat.Min(r, g), b);

    private static void ClipColor(ref float r, ref float g, ref float b)
    {
        float l = Lum(r, g, b);
        float mn = HbFloat.Min(HbFloat.Min(r, g), b);
        float mx = HbFloat.Max(HbFloat.Max(r, g), b);
        if (mn < 0f)
        {
            float d = l - mn;
            if (d > 0f)
            {
                r = l + ((r - l) * l / d);
                g = l + ((g - l) * l / d);
                b = l + ((b - l) * l / d);
            }
        }
        if (mx > 1f)
        {
            float d = mx - l;
            if (d > 0f)
            {
                r = l + ((r - l) * (1f - l) / d);
                g = l + ((g - l) * (1f - l) / d);
                b = l + ((b - l) * (1f - l) / d);
            }
        }
    }

    private static void SetLum(ref float r, ref float g, ref float b, float l)
    {
        float d = l - Lum(r, g, b);
        r += d;
        g += d;
        b += d;
        ClipColor(ref r, ref g, ref b);
    }

    private static void SetSatInner(ref float mn, ref float mid, ref float mx, float s)
    {
        if (mx > mn)
        {
            mid = (mid - mn) * s / (mx - mn);
            mx = s;
        }
        else
        {
            mid = mx = 0f;
        }
        mn = 0f;
    }

    private static void SetSat(ref float r, ref float g, ref float b, float s)
    {
        if (r <= g)
        {
            if (g <= b)
            {
                SetSatInner(ref r, ref g, ref b, s);
            }
            else if (r <= b)
            {
                SetSatInner(ref r, ref b, ref g, s);
            }
            else
            {
                SetSatInner(ref b, ref r, ref g, s);
            }
        }
        else
        {
            if (r <= b)
            {
                SetSatInner(ref g, ref r, ref b, s);
            }
            else if (g <= b)
            {
                SetSatInner(ref g, ref b, ref r, s);
            }
            else
            {
                SetSatInner(ref b, ref g, ref r, s);
            }
        }
    }

    private static uint HslBlend(uint src, uint dst, CompositeMode mode)
    {
        Unpack(src, out float sr, out float sg, out float sb, out float sa);
        Unpack(dst, out float dr, out float dg, out float db, out float da);
        float usr = sa > 0f ? sr / sa : 0f;
        float usg = sa > 0f ? sg / sa : 0f;
        float usb = sa > 0f ? sb / sa : 0f;
        float udr = da > 0f ? dr / da : 0f;
        float udg = da > 0f ? dg / da : 0f;
        float udb = da > 0f ? db / da : 0f;
        float br, bg, bb;
        if (mode == CompositeMode.HslHue)
        {
            br = usr;
            bg = usg;
            bb = usb;
            SetSat(ref br, ref bg, ref bb, Sat(udr, udg, udb));
            SetLum(ref br, ref bg, ref bb, Lum(udr, udg, udb));
        }
        else if (mode == CompositeMode.HslSaturation)
        {
            br = udr;
            bg = udg;
            bb = udb;
            SetSat(ref br, ref bg, ref bb, Sat(usr, usg, usb));
            SetLum(ref br, ref bg, ref bb, Lum(udr, udg, udb));
        }
        else if (mode == CompositeMode.HslColor)
        {
            br = usr;
            bg = usg;
            bb = usb;
            SetLum(ref br, ref bg, ref bb, Lum(udr, udg, udb));
        }
        else
        {
            br = udr;
            bg = udg;
            bb = udb;
            SetLum(ref br, ref bg, ref bb, Lum(usr, usg, usb));
        }
        return Mix(sa, da, usr, usg, usb, udr, udg, udb, br, bg, bb);
    }

    private static uint AddSat(uint a, uint b) => RasterPixel.Pack(
        Math.Min(255u, (a & 0xFF) + (b & 0xFF)),
        Math.Min(255u, ((a >> 8) & 0xFF) + ((b >> 8) & 0xFF)),
        Math.Min(255u, ((a >> 16) & 0xFF) + ((b >> 16) & 0xFF)),
        Math.Min(255u, (a >> 24) + (b >> 24)));

    /// <summary><c>composite_pixel</c>.</summary>
    public static uint CompositePixel(uint src, uint dst, CompositeMode mode)
    {
        uint sa = src >> 24;
        uint da = dst >> 24;
        switch (mode)
        {
            case CompositeMode.Clear:
                return 0;
            case CompositeMode.Src:
                return src;
            case CompositeMode.Dest:
                return dst;
            case CompositeMode.SrcOver:
                return RasterPixel.SrcOver(src, dst);
            case CompositeMode.DestOver:
                return RasterPixel.SrcOver(dst, src);
            case CompositeMode.SrcIn:
                return RasterPixel.AlphaMul(src, da);
            case CompositeMode.DestIn:
                return RasterPixel.AlphaMul(dst, sa);
            case CompositeMode.SrcOut:
                return RasterPixel.AlphaMul(src, 255 - da);
            case CompositeMode.DestOut:
                return RasterPixel.AlphaMul(dst, 255 - sa);
            case CompositeMode.SrcAtop:
                return AddSat(RasterPixel.AlphaMul(src, da), RasterPixel.AlphaMul(dst, 255 - sa));
            case CompositeMode.DestAtop:
                return AddSat(RasterPixel.AlphaMul(dst, sa), RasterPixel.AlphaMul(src, 255 - da));
            case CompositeMode.Xor:
                return AddSat(RasterPixel.AlphaMul(src, 255 - da), RasterPixel.AlphaMul(dst, 255 - sa));
            case CompositeMode.Plus:
                return AddSat(src, dst);
            case CompositeMode.Multiply:
            case CompositeMode.Screen:
            case CompositeMode.Overlay:
            case CompositeMode.Darken:
            case CompositeMode.Lighten:
            case CompositeMode.ColorDodge:
            case CompositeMode.ColorBurn:
            case CompositeMode.HardLight:
            case CompositeMode.SoftLight:
            case CompositeMode.Difference:
            case CompositeMode.Exclusion:
                return SeparableBlend(src, dst, mode);
            case CompositeMode.HslHue:
            case CompositeMode.HslSaturation:
            case CompositeMode.HslColor:
            case CompositeMode.HslLuminosity:
                return HslBlend(src, dst, mode);
            default:
                return RasterPixel.SrcOver(src, dst);
        }
    }

    /// <summary><c>hb_raster_composite_mode_ignores_clear_source</c>.</summary>
    public static bool IgnoresClearSource(CompositeMode mode) => mode switch
    {
        CompositeMode.Dest or CompositeMode.SrcOver or CompositeMode.DestOut or CompositeMode.SrcAtop
            or CompositeMode.Xor or CompositeMode.Plus => true,
        _ => false,
    };
}
