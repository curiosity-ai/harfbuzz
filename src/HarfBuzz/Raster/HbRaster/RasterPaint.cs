// Port of hb-raster-paint.{hh,cc}: hb_raster_paint_t, the color-glyph painter of hb-raster. Paints
// COLRv0/v1, sbix and CBDT glyphs (or any paint calls) into a premultiplied BGRA32 image: a stack of
// transforms, a stack of A8 clip masks (rectangles kept as rectangles), group surfaces composited in
// every mode, solid fills, images (bilinear, supersampled when shrunk), and linear, radial and sweep
// gradients (premultiplied interpolation, a 256-entry lookup table for large fills). An outline
// budget, shared with the clip rasterizer, and a pixel budget bound the work of a paint session.
using System.Buffers.Binary;

namespace HarfBuzz.Raster;

/// <summary>An A8 clip mask, or a rectangle (<c>hb_raster_clip_t</c>).</summary>
internal sealed class RasterClip
{
    public byte[] Alpha = [];
    public int AlphaLength;
    public uint Width, Height, Stride;
    public bool IsRect = true;
    public int RectX0, RectY0, RectX1, RectY1;
    public uint MinX, MinY, MaxX, MaxY;

    public void InitFull(uint w, uint h)
    {
        Width = w;
        Height = h;
        Stride = (w + 3u) & ~3u;
        IsRect = true;
        RectX0 = 0;
        RectY0 = 0;
        RectX1 = (int)w;
        RectY1 = (int)h;
        MinX = 0;
        MinY = 0;
        MaxX = w;
        MaxY = h;
    }

    public bool IsEmpty => MinX >= MaxX || MinY >= MaxY;

    public void UpdateBoundsFromRect()
    {
        MinX = (uint)Math.Max(RectX0, 0);
        MinY = (uint)Math.Max(RectY0, 0);
        MaxX = (uint)Math.Max(Math.Min(RectX1, (int)Width), 0);
        MaxY = (uint)Math.Max(Math.Min(RectY1, (int)Height), 0);
    }

    public bool HasValidAlphaMask
    {
        get
        {
            if (IsRect)
            {
                return true;
            }
            if (Alpha.Length == 0 || Stride < Width)
            {
                return false;
            }
            return (ulong)Stride * Height <= (ulong)AlphaLength;
        }
    }

    public void ClearAlpha()
    {
        if (IsRect || MinX >= MaxX || !HasValidAlphaMask)
        {
            return;
        }
        for (uint y = MinY; y < MaxY; y++)
        {
            Alpha.AsSpan((int)((y * Stride) + MinX), (int)(MaxX - MinX)).Clear();
        }
    }
}

/// <summary>
/// The color-glyph painter of hb-raster (<c>hb_raster_paint_t</c>): paint funcs (pass it to
/// <see cref="Font.PaintGlyph{TPaint}"/>, or use <see cref="PaintGlyph"/>) that render into a
/// premultiplied <see cref="RasterFormat.Bgra32"/> <see cref="RasterImage"/>.
/// </summary>
public sealed class RasterPaint : IPaintFuncs, IPaintFillGlyph, IPaintBudget
{
    private const int GradientLutSize = 256;
    private const uint GradientLutMinPixels = 64u * 64u;

    /// <summary><c>HB_RASTER_MAX_PAINT_STORAGE</c>.</summary>
    private const ulong MaxPaintStorage = 256UL << 20;

    private PaintTransform _baseTransform = PaintTransform.Identity;
    private float _xScaleFactor = 1f, _yScaleFactor = 1f;
    private RasterExtents _fixedExtents;
    private bool _hasExtents;
    private Color _foreground = HarfBuzz.Color.FromBgra(0, 0, 0, 255);
    private Color _background = HarfBuzz.Color.FromBgra(0, 0, 0, 0);
    private uint _palette;
    private Dictionary<uint, Color>? _customPalette;

    private readonly List<PaintTransform> _transformStack = [];
    private readonly List<RasterClip> _clipStack = [];
    private readonly List<RasterClip> _clipCache = [];
    private readonly List<RasterImage> _surfaceStack = [];
    private readonly List<RasterImage> _surfaceCache = [];
    private readonly ColorStopList _scratchColorStops = new();
    private readonly RasterDraw _clipRdr = new();

    private long _budget = RasterBudget.Default;
    private long _budgetRemaining = RasterBudget.Glyph;
    private long _pixelRemaining = RasterBudget.RasterPixels;

    private ulong _storageBytes;
    private ulong _storageLimit = MaxPaintStorage;

    /// <summary><c>hb_raster_paint_create_or_fail</c>.</summary>
    public static RasterPaint? CreateOrFail() => new();

    // ---- Budget.

    /// <summary>Sets the outline work budget of a paint session (<see cref="RasterBudget"/>); returns true.</summary>
    public bool SetBudget(long budget)
    {
        _budget = RasterBudget.Normalize(budget);
        RechargeBudget();
        return true;
    }

    /// <summary>The budget policy set with <see cref="SetBudget"/>.</summary>
    public long Budget => _budget;

    /// <summary>What is left of the session's outline budget; negative once spent.</summary>
    public long BudgetRemaining => _budgetRemaining;

    ref long IPaintBudget.PaintBudgetRemaining() => ref _budgetRemaining;

    /// <summary>For tests: the storage cap of the session's buffers.</summary>
    internal ulong StorageLimit
    {
        get => _storageLimit;
        set => _storageLimit = value;
    }

    // For tests (src/test-raster-paint.cc reads these internals).
    internal ulong StorageBytes => _storageBytes;

    internal long PixelRemaining
    {
        get => _pixelRemaining;
        set => _pixelRemaining = value;
    }

    internal List<RasterImage> SurfaceStack => _surfaceStack;

    internal List<RasterImage> SurfaceCache => _surfaceCache;

    internal List<RasterClip> ClipStack => _clipStack;

    internal List<RasterClip> ClipCache => _clipCache;

    private RasterExtents SurfaceExtents => _surfaceStack.Count != 0 ? _surfaceStack[0]._extents : _fixedExtents;

    private long DefaultPixelBudget
    {
        get
        {
            RasterExtents e = SurfaceExtents;
            return Math.Max(RasterBudget.RasterPixels, RasterBudget.RasterPaintPasses * e.Width * e.Height);
        }
    }

    private void RechargeBudget()
    {
        _budgetRemaining = _budget == RasterBudget.Default ? RasterBudget.Glyph : _budget;
        _pixelRemaining = _budget == RasterBudget.Unlimited ? _budget
            : (_surfaceStack.Count != 0 ? DefaultPixelBudget : RasterBudget.RasterPixels);
    }

    private bool ChargeWork(long work)
    {
        if (_pixelRemaining < 0)
        {
            return false;
        }
        _pixelRemaining -= work;
        return true;
    }

    private bool PrechargeWork(long work)
    {
        if (_pixelRemaining < work)
        {
            _pixelRemaining = -1;
            return false;
        }
        _pixelRemaining -= work;
        return true;
    }

    // ---- Storage (reserve_storage, prepare_buffer).

    private bool ReserveStorage(ulong size, ulong limit, ref byte[]? buffer, ref int bufferLength)
    {
        uint capacity = buffer is null ? 0u : (uint)buffer.Length;
        ulong growth = size > capacity ? size - capacity : 0;
        if (_storageBytes + growth <= limit)
        {
            _storageBytes += growth;
            return true;
        }
        _surfaceCache.Clear();
        _clipCache.Clear();
        _storageBytes = 0;
        foreach (RasterImage s in _surfaceStack)
        {
            _storageBytes += (ulong)s.Capacity;
        }
        foreach (RasterClip c in _clipStack)
        {
            _storageBytes += (ulong)c.Alpha.Length;
        }
        if (capacity > size)
        {
            if (_storageBytes + capacity <= limit)
            {
                size = capacity;
            }
            else if (buffer is not null)
            {
                buffer = [];
                bufferLength = 0;
            }
        }
        if (_storageBytes + size > limit)
        {
            return false;
        }
        _storageBytes += size;
        return true;
    }

    private bool PrepareImageBuffer(RasterImage img, ulong size, ulong limit)
    {
        if (size > (ulong)RasterImage.MaxBufferSize)
        {
            return false;
        }
        byte[]? buf = img._buffer;
        int len = img._length;
        if (!ReserveStorage(size, limit, ref buf, ref len))
        {
            img._buffer = buf ?? [];
            img._length = len;
            return false;
        }
        img._buffer = buf ?? [];
        img._length = len;
        if (size > (ulong)img._buffer.Length)
        {
            img.Reserve((int)size, exact: true);
        }
        return true;
    }

    private bool AllocClipAlpha(RasterClip clip)
    {
        ulong size = (ulong)clip.Stride * clip.Height;
        if (size > (ulong)RasterImage.MaxBufferSize)
        {
            return false;
        }
        byte[]? buf = clip.Alpha;
        int len = clip.AlphaLength;
        bool ok = ReserveStorage(size, _storageLimit, ref buf, ref len);
        clip.Alpha = buf ?? [];
        clip.AlphaLength = len;
        if (!ok)
        {
            return false;
        }
        if (size > (ulong)clip.Alpha.Length)
        {
            // alloc_exact, then resize: the new bytes are zero, as the C++ zero-fills them.
            byte[] b = new byte[(int)size];
            clip.Alpha.AsSpan(0, clip.AlphaLength).CopyTo(b);
            clip.Alpha = b;
        }
        if (size > (ulong)clip.AlphaLength)
        {
            clip.AlphaLength = (int)size;
        }
        return true;
    }

    private RasterImage? TakeSurface()
    {
        RasterImage img;
        if (_surfaceCache.Count != 0)
        {
            img = _surfaceCache[^1];
            _surfaceCache.RemoveAt(_surfaceCache.Count - 1);
        }
        else
        {
            img = new RasterImage();
        }
        RasterFormat format = img._format;
        RasterExtents layout = img._extents;
        RasterExtents extents = SurfaceExtents;
        ulong stride = Math.Max((ulong)extents.Width * 4, extents.Stride);
        ulong size = stride <= uint.MaxValue ? stride * extents.Height : ulong.MaxValue;
        ulong limit = _surfaceStack.Count != 0 ? _storageLimit : Math.Max(size, _storageLimit);
        int oldCapacity = img.Capacity;
        if (!PrepareImageBuffer(img, size, limit) || !img.ConfigureCore(RasterFormat.Bgra32, extents))
        {
            return null;
        }
        if (img.Capacity < oldCapacity || img._format != format ||
            img._extents.Width != layout.Width || img._extents.Height != layout.Height || img._extents.Stride != layout.Stride)
        {
            img.Painted = new RasterBox(0, 0, img._extents.Width, img._extents.Height);
        }
        return img;
    }

    private RasterImage? AcquireSurface()
    {
        RasterImage? img = TakeSurface();
        img?.ClearPainted();
        return img;
    }

    private void MarkPainted(RasterImage surf)
    {
        RasterClip clip = CurrentClip;
        surf.Painted.Add(new RasterBox(clip.MinX, clip.MinY, clip.MaxX, clip.MaxY));
    }

    private void ReleaseSurface(RasterImage img)
    {
        if ((ulong)img.Capacity > _storageLimit)
        {
            return;
        }
        _surfaceCache.Add(img);
    }

    private RasterClip AcquireClip(uint w, uint h)
    {
        RasterClip clip;
        if (_clipCache.Count != 0)
        {
            clip = _clipCache[^1];
            _clipCache.RemoveAt(_clipCache.Count - 1);
        }
        else
        {
            clip = new RasterClip();
        }
        clip.Width = w;
        clip.Height = h;
        clip.Stride = (w + 3u) & ~3u;
        clip.IsRect = false;
        clip.RectX0 = clip.RectY0 = 0;
        clip.RectX1 = clip.RectY1 = 0;
        clip.MinX = clip.MinY = clip.MaxX = clip.MaxY = 0;
        return clip;
    }

    private void ReleaseClip(RasterClip clip)
    {
        if (clip.Alpha.Length != 0)
        {
            clip.ClearAlpha();
            _clipCache.Add(clip);
        }
    }

    private void ReleaseAllClips()
    {
        while (_clipStack.Count != 0)
        {
            RasterClip c = _clipStack[^1];
            _clipStack.RemoveAt(_clipStack.Count - 1);
            ReleaseClip(c);
        }
    }

    private RasterImage? CurrentSurface => _surfaceStack.Count != 0 ? _surfaceStack[^1] : null;

    private RasterClip CurrentClip => _clipStack[^1];

    private PaintTransform CurrentTransform => _transformStack.Count == 0 ? PaintTransform.Identity : _transformStack[^1];

    private PaintTransform ApplyScaleFactor(PaintTransform t) => new(
        t.XX / _xScaleFactor, t.YX / _yScaleFactor, t.XY / _xScaleFactor, t.YY / _yScaleFactor, t.X0 / _xScaleFactor, t.Y0 / _yScaleFactor);

    private PaintTransform CurrentEffectiveTransform => ApplyScaleFactor(CurrentTransform);

    private bool FetchColorStops(ColorLine colorLine)
    {
        if (colorLine.Stops.Length == 0)
        {
            _scratchColorStops.Clear();
            return false;
        }
        _scratchColorStops.CopyFrom(colorLine.Stops);
        return true;
    }

    private static uint ColorToPremulPixel(Color color)
    {
        uint a = color.Alpha;
        uint r = RasterPixel.Div255(color.Red * a);
        uint g = RasterPixel.Div255(color.Green * a);
        uint b = RasterPixel.Div255(color.Blue * a);
        return b | (g << 8) | (r << 16) | (a << 24);
    }

    // ---- Configuration (public API).

    /// <summary><c>hb_raster_paint_set_transform</c>: the base transform from glyph space to pixels.</summary>
    public void SetTransform(float xx, float yx, float xy, float yy, float dx, float dy) => _baseTransform = new PaintTransform(xx, yx, xy, yy, dx, dy);

    /// <summary><c>hb_raster_paint_get_transform</c>.</summary>
    public PaintTransform Transform => _baseTransform;

    /// <summary><c>hb_raster_paint_set_scale_factor</c>.</summary>
    public void SetScaleFactor(float xScaleFactor, float yScaleFactor)
    {
        _xScaleFactor = xScaleFactor > 0f ? xScaleFactor : 1f;
        _yScaleFactor = yScaleFactor > 0f ? yScaleFactor : 1f;
    }

    /// <summary><c>hb_raster_paint_get_scale_factor</c>.</summary>
    public (float X, float Y) ScaleFactor => (_xScaleFactor, _yScaleFactor);

    /// <summary><c>hb_raster_paint_set_extents</c>: the image to paint into; cleared by <see cref="Render"/>.</summary>
    public void SetExtents(in RasterExtents extents)
    {
        _fixedExtents = extents;
        _hasExtents = true;
        if (_fixedExtents.Stride == 0)
        {
            _fixedExtents.Stride = _fixedExtents.Width * 4;
        }
    }

    /// <summary><c>hb_raster_paint_get_extents</c>.</summary>
    public bool TryGetExtents(out RasterExtents extents)
    {
        extents = _fixedExtents;
        return _hasExtents;
    }

    /// <summary><c>hb_raster_paint_set_glyph_extents</c>: extents of the transformed glyph box (at most 4096 a side).</summary>
    public bool SetGlyphExtents(in GlyphExtents glyphExtents)
    {
        float x0 = glyphExtents.XBearing;
        float y0 = glyphExtents.YBearing;
        float x1 = (float)glyphExtents.XBearing + glyphExtents.Width;
        float y1 = (float)glyphExtents.YBearing + glyphExtents.Height;
        float xmin = HbFloat.Min(x0, x1), xmax = HbFloat.Max(x0, x1);
        float ymin = HbFloat.Min(y0, y1), ymax = HbFloat.Max(y0, y1);
        Span<float> px = [xmin, xmin, xmax, xmax];
        Span<float> py = [ymin, ymax, ymin, ymax];
        PaintTransform t = ApplyScaleFactor(_baseTransform);
        float txMin = 0, txMax = 0, tyMin = 0, tyMax = 0;
        for (int i = 0; i < 4; i++)
        {
            float tx = t.X0 + (t.XX * px[i]) + (t.XY * py[i]);
            float ty = t.Y0 + (t.YX * px[i]) + (t.YY * py[i]);
            if (i == 0)
            {
                txMin = txMax = tx;
                tyMin = tyMax = ty;
                continue;
            }
            txMin = HbFloat.Min(txMin, tx);
            txMax = HbFloat.Max(txMax, tx);
            tyMin = HbFloat.Min(tyMin, ty);
            tyMax = HbFloat.Max(tyMax, ty);
        }
        int ex0 = HbFloat.ClampToInt(MathF.Floor(txMin));
        int ey0 = HbFloat.ClampToInt(MathF.Floor(tyMin));
        int ex1 = HbFloat.ClampToInt(MathF.Ceiling(txMax));
        int ey1 = HbFloat.ClampToInt(MathF.Ceiling(tyMax));
        if (ex1 <= ex0 || ey1 <= ey0)
        {
            _fixedExtents = default;
            _hasExtents = false;
            return false;
        }
        _fixedExtents = new RasterExtents(ex0, ey0,
            (uint)Math.Min((long)ex1 - ex0, RasterDraw.MaxAutoDimension),
            (uint)Math.Min((long)ey1 - ey0, RasterDraw.MaxAutoDimension), 0);
        _hasExtents = true;
        _fixedExtents.Stride = _fixedExtents.Width * 4;
        return true;
    }

    /// <summary><c>hb_raster_paint_set_foreground</c> / <c>get_foreground</c>.</summary>
    public Color Foreground
    {
        get => _foreground;
        set => _foreground = value;
    }

    /// <summary><c>hb_raster_paint_set_background</c> / <c>get_background</c>: what the image starts as.</summary>
    public Color Background
    {
        get => _background;
        set => _background = value;
    }

    /// <summary><c>hb_raster_paint_set_palette</c> / <c>get_palette</c>.</summary>
    public uint Palette
    {
        get => _palette;
        set => _palette = value;
    }

    /// <summary><c>hb_raster_paint_clear_custom_palette_colors</c>.</summary>
    public void ClearCustomPaletteColors() => _customPalette?.Clear();

    /// <summary><c>hb_raster_paint_set_custom_palette_color</c>: overrides a palette entry.</summary>
    public bool SetCustomPaletteColor(uint colorIndex, Color color)
    {
        _customPalette ??= [];
        _customPalette[colorIndex] = color;
        return true;
    }

    private bool PaintGlyphImpl(Font font, uint glyph, bool fallible)
    {
        if (!_hasExtents && font.TryGetGlyphExtents(glyph, out GlyphExtents ge))
        {
            SetGlyphExtents(ge);
        }
        PushTransform(_baseTransform.XX, _baseTransform.YX, _baseTransform.XY, _baseTransform.YY, _baseTransform.X0, _baseTransform.Y0);
        RasterPaint self = this;
        bool ret = true;
        if (fallible)
        {
            ret = font.TryPaintGlyph(glyph, ref self, _palette, _foreground);
        }
        else
        {
            font.PaintGlyph(glyph, ref self, _palette, _foreground);
        }
        PopTransform();
        return ret;
    }

    /// <summary><c>hb_raster_paint_glyph_or_fail</c>: false if the glyph has no color paint.</summary>
    public bool PaintGlyphOrFail(Font font, uint glyph) => PaintGlyphImpl(font, glyph, true);

    /// <summary><c>hb_raster_paint_glyph</c>: paints the glyph, an outline glyph in the foreground.</summary>
    public void PaintGlyph(Font font, uint glyph) => PaintGlyphImpl(font, glyph, false);

    /// <summary>
    /// <c>hb_raster_paint_render</c>: the painted image (of the extents set before painting), or null
    /// if none were set; clears the session.
    /// </summary>
    public RasterImage? Render()
    {
        try
        {
            if (!_hasExtents)
            {
                return null;
            }
            RasterImage? result;
            if (_surfaceStack.Count != 0)
            {
                result = _surfaceStack[0];
                for (int i = 1; i < _surfaceStack.Count; i++)
                {
                    ReleaseSurface(_surfaceStack[i]);
                }
                _surfaceStack.Clear();
            }
            else
            {
                result = AcquireSurface();
                if (result is null)
                {
                    return null;
                }
            }
            _storageBytes -= (ulong)result.Capacity;
            return result;
        }
        finally
        {
            Clear();
        }
    }

    /// <summary><c>hb_raster_paint_clear</c>: drops the session's state and extents, keeping the configuration.</summary>
    public void Clear()
    {
        _fixedExtents = default;
        _hasExtents = false;
        _transformStack.Clear();
        ReleaseAllClips();
        foreach (RasterImage s in _surfaceStack)
        {
            ReleaseSurface(s);
        }
        _surfaceStack.Clear();
        RechargeBudget();
        _clipRdr.Reset();
    }

    /// <summary><c>hb_raster_paint_reset</c>: also resets the configuration.</summary>
    public void Reset()
    {
        _baseTransform = PaintTransform.Identity;
        _xScaleFactor = 1f;
        _yScaleFactor = 1f;
        _foreground = HarfBuzz.Color.FromBgra(0, 0, 0, 255);
        _background = HarfBuzz.Color.FromBgra(0, 0, 0, 0);
        _palette = 0;
        _budget = RasterBudget.Default;
        ClearCustomPaletteColors();
        Clear();
    }

    /// <summary><c>hb_raster_paint_recycle_image</c>: gives back an image for later renders to reuse.</summary>
    public void RecycleImage(RasterImage? image)
    {
        if (image is null)
        {
            return;
        }
        byte[]? none = null;
        int noneLength = 0;
        if (!ReserveStorage((ulong)image.Capacity, _storageLimit, ref none, ref noneLength))
        {
            return;
        }
        image.Painted = new RasterBox(0, 0, image._extents.Width, image._extents.Height);
        ReleaseSurface(image);
    }

    // ---- Paint callbacks.

    private void EnsureInitialized()
    {
        if (_surfaceStack.Count != 0)
        {
            return;
        }
        if (!ChargeWork((long)_fixedExtents.Width * _fixedExtents.Height))
        {
            return;
        }
        RasterImage? root = AcquireSurface();
        if (root is null)
        {
            return;
        }
        if (_background.Alpha != 0)
        {
            uint bg = RasterPixel.Store(ColorToPremulPixel(_background));
            RasterExtents ext = root._extents;
            for (uint y = 0; y < ext.Height; y++)
            {
                RasterPixel.Row(root._buffer, (int)(y * ext.Stride), (int)ext.Width).Fill(bg);
            }
            root.Painted = new RasterBox(0, 0, ext.Width, ext.Height);
        }
        _surfaceStack.Add(root);
        if (_budget != RasterBudget.Unlimited)
        {
            RechargeBudget();
        }
        var clip = new RasterClip();
        clip.InitFull(_fixedExtents.Width, _fixedExtents.Height);
        _clipStack.Add(clip);
    }

    /// <inheritdoc/>
    public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        EnsureInitialized();
        PaintTransform t = CurrentTransform.Multiply(new PaintTransform(xx, yx, xy, yy, dx, dy));
        _transformStack.Add(t);
    }

    /// <inheritdoc/>
    public void PopTransform()
    {
        if (_transformStack.Count != 0)
        {
            _transformStack.RemoveAt(_transformStack.Count - 1);
        }
    }

    /// <inheritdoc/>
    public bool ColorGlyph(uint glyph, Font font) => false;

    private void AttachClipRdr(RasterDraw rdr, RasterImage surf)
    {
        RasterClip clip = CurrentClip;
        rdr.SetClipBox(
            (float)surf._extents.XOrigin + (float)clip.MinX,
            (float)surf._extents.YOrigin + (float)clip.MinY,
            (float)surf._extents.XOrigin + (float)clip.MaxX,
            (float)surf._extents.YOrigin + (float)clip.MaxY);
        rdr.SetBudget(_budget == RasterBudget.Unlimited ? _budget : _budgetRemaining);
    }

    private void ReadbackBudget(RasterDraw rdr) => _budgetRemaining = rdr.BudgetRemaining;

    private void PushEmptyClip(uint w, uint h)
    {
        RasterClip c = AcquireClip(w, h);
        c.InitFull(w, h);
        c.IsRect = true;
        c.RectX0 = c.RectY0 = 0;
        c.RectX1 = c.RectY1 = 0;
        c.MinX = c.MinY = c.MaxX = c.MaxY = 0;
        _clipStack.Add(c);
    }

    private static bool IntersectMask(RasterImage surf, in RasterExtents maskExt, RasterClip clip, uint w, uint h,
        out long maskX0, out long maskY0, out uint ix0, out uint iy0, out uint ix1, out uint iy1)
    {
        long mx0 = (long)maskExt.XOrigin - surf._extents.XOrigin;
        long my0 = (long)maskExt.YOrigin - surf._extents.YOrigin;
        long x0 = Math.Max(clip.MinX, Math.Max(mx0, 0));
        long y0 = Math.Max(clip.MinY, Math.Max(my0, 0));
        long x1 = Math.Min(clip.MaxX, Math.Min(mx0 + maskExt.Width, w));
        long y1 = Math.Min(clip.MaxY, Math.Min(my0 + maskExt.Height, h));
        maskX0 = maskY0 = 0;
        ix0 = iy0 = ix1 = iy1 = 0;
        if (x0 >= x1 || y0 >= y1)
        {
            return false;
        }
        maskX0 = mx0;
        maskY0 = my0;
        ix0 = (uint)x0;
        iy0 = (uint)y0;
        ix1 = (uint)x1;
        iy1 = (uint)y1;
        return true;
    }

    private void FinalizePathClip(RasterDraw rdr, RasterImage surf, uint w, uint h)
    {
        if (!PrechargeWork(rdr.GetPixelWork()))
        {
            rdr.Clear();
            PushEmptyClip(w, h);
            return;
        }
        RasterImage? maskImg = rdr.Render();
        if (maskImg is null)
        {
            PushEmptyClip(w, h);
            return;
        }
        ReadOnlySpan<byte> maskBuf = maskImg.Buffer;
        RasterExtents maskExt = maskImg._extents;
        RasterClip oldClip = CurrentClip;
        long maskX0 = 0, maskY0 = 0;
        uint ix0 = 0, iy0 = 0, ix1 = 0, iy1 = 0;
        bool overlaps = oldClip.HasValidAlphaMask &&
            IntersectMask(surf, maskExt, oldClip, w, h, out maskX0, out maskY0, out ix0, out iy0, out ix1, out iy1);
        if (!ChargeWork(((long)maskExt.Width * maskExt.Height) + ((long)(ix1 - ix0) * (iy1 - iy0))) || !overlaps)
        {
            rdr.RecycleImage(maskImg);
            PushEmptyClip(w, h);
            return;
        }
        RasterClip newClip = AcquireClip(w, h);
        if (!AllocClipAlpha(newClip))
        {
            rdr.RecycleImage(maskImg);
            PushEmptyClip(w, h);
            return;
        }
        newClip.MinX = w;
        newClip.MinY = h;
        newClip.MaxX = 0;
        newClip.MaxY = 0;
        byte[] outAlpha = newClip.Alpha;
        if (oldClip.IsRect)
        {
            for (uint y = iy0; y < iy1; y++)
            {
                int maskRow = (int)(uint)((long)y - maskY0) * (int)maskExt.Stride;
                int outRow = (int)(y * newClip.Stride);
                uint rowMin = ix1, rowMax = ix0;
                int mx = (int)(uint)((long)ix0 - maskX0);
                for (uint x = ix0; x < ix1; x++)
                {
                    byte a = maskBuf[maskRow + mx++];
                    outAlpha[outRow + (int)x] = a;
                    if (a != 0 && rowMin == ix1)
                    {
                        rowMin = x;
                        rowMax = x + 1;
                    }
                    else if (a != 0)
                    {
                        rowMax = x + 1;
                    }
                }
                if (rowMin < rowMax)
                {
                    newClip.MinX = Math.Min(newClip.MinX, rowMin);
                    newClip.MinY = Math.Min(newClip.MinY, y);
                    newClip.MaxX = Math.Max(newClip.MaxX, rowMax);
                    newClip.MaxY = Math.Max(newClip.MaxY, y + 1);
                }
            }
        }
        else
        {
            for (uint y = iy0; y < iy1; y++)
            {
                int oldRow = (int)(y * oldClip.Stride);
                int maskRow = (int)(uint)((long)y - maskY0) * (int)maskExt.Stride;
                int outRow = (int)(y * newClip.Stride);
                uint rowMin = ix1, rowMax = ix0;
                for (uint x = ix0; x < ix1; x++)
                {
                    int mx = (int)(uint)((long)x - maskX0);
                    byte a = RasterPixel.Div255((uint)(maskBuf[maskRow + mx] * oldClip.Alpha[oldRow + (int)x]));
                    outAlpha[outRow + (int)x] = a;
                    if (a != 0)
                    {
                        rowMin = Math.Min(rowMin, x);
                        rowMax = x + 1;
                    }
                }
                if (rowMin < rowMax)
                {
                    newClip.MinX = Math.Min(newClip.MinX, rowMin);
                    newClip.MinY = Math.Min(newClip.MinY, y);
                    newClip.MaxX = Math.Max(newClip.MaxX, rowMax);
                    newClip.MaxY = Math.Max(newClip.MaxY, y + 1);
                }
            }
        }
        rdr.RecycleImage(maskImg);
        _clipStack.Add(newClip);
    }

    /// <inheritdoc/>
    public void PushClipGlyph(uint glyph, Font font)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null)
        {
            return;
        }
        uint w = surf._extents.Width, h = surf._extents.Height;
        if (_budgetRemaining < 0 || CurrentClip.IsEmpty)
        {
            PushEmptyClip(w, h);
            return;
        }
        RasterDraw rdr = _clipRdr;
        PaintTransform t = CurrentEffectiveTransform;
        rdr.SetTransform(t.XX, t.YX, t.XY, t.YY, t.X0, t.Y0);
        AttachClipRdr(rdr, surf);
        rdr.DrawGlyph(font, glyph);
        ReadbackBudget(rdr);
        FinalizePathClip(rdr, surf, w, h);
    }

    /// <inheritdoc/>
    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
    {
        EnsureInitialized();
        if (_surfaceStack.Count == 0)
        {
            return;
        }
        PaintTransform t = CurrentEffectiveTransform;
        RasterImage surf = CurrentSurface!;
        uint w = surf._extents.Width, h = surf._extents.Height;
        bool isAxisAligned = t.XY == 0f && t.YX == 0f;
        Span<float> cx = [xMin, xMax, xMax, xMin];
        Span<float> cy = [yMin, yMin, yMax, yMax];
        for (int i = 0; i < 4; i++)
        {
            float nx = t.X0 + (t.XX * cx[i]) + (t.XY * cy[i]);
            float ny = t.Y0 + (t.YX * cx[i]) + (t.YY * cy[i]);
            cx[i] = nx;
            cy[i] = ny;
        }
        float fminX = cx[0], fminY = cy[0], fmaxX = cx[0], fmaxY = cy[0];
        for (int i = 1; i < 4; i++)
        {
            fminX = HbFloat.Min(fminX, cx[i]);
            fminY = HbFloat.Min(fminY, cy[i]);
            fmaxX = HbFloat.Max(fmaxX, cx[i]);
            fmaxY = HbFloat.Max(fmaxY, cy[i]);
        }
        int px0 = HbFloat.ClampToInt((double)MathF.Floor(fminX) - surf._extents.XOrigin);
        int py0 = HbFloat.ClampToInt((double)MathF.Floor(fminY) - surf._extents.YOrigin);
        int px1 = HbFloat.ClampToInt((double)MathF.Ceiling(fmaxX) - surf._extents.XOrigin);
        int py1 = HbFloat.ClampToInt((double)MathF.Ceiling(fmaxY) - surf._extents.YOrigin);
        px0 = Math.Max(px0, 0);
        py0 = Math.Max(py0, 0);
        px1 = Math.Min(px1, (int)w);
        py1 = Math.Min(py1, (int)h);

        RasterClip oldClip = CurrentClip;
        if (!oldClip.HasValidAlphaMask)
        {
            PushEmptyClip(w, h);
            return;
        }
        int iy0i = Math.Max(py0, (int)oldClip.MinY);
        int iy1i = Math.Min(py1, (int)oldClip.MaxY);
        int ix0i = Math.Max(px0, (int)oldClip.MinX);
        int ix1i = Math.Min(px1, (int)oldClip.MaxX);
        bool overlaps = ix0i < ix1i && iy0i < iy1i;
        if (!(isAxisAligned && oldClip.IsRect) && !ChargeWork(overlaps ? (long)(ix1i - ix0i) * (iy1i - iy0i) : 0))
        {
            PushEmptyClip(w, h);
            return;
        }
        RasterClip newClip = AcquireClip(w, h);
        if (isAxisAligned && oldClip.IsRect)
        {
            newClip.IsRect = true;
            newClip.RectX0 = Math.Max(px0, oldClip.RectX0);
            newClip.RectY0 = Math.Max(py0, oldClip.RectY0);
            newClip.RectX1 = Math.Min(px1, oldClip.RectX1);
            newClip.RectY1 = Math.Min(py1, oldClip.RectY1);
            newClip.UpdateBoundsFromRect();
        }
        else if (isAxisAligned)
        {
            newClip.IsRect = false;
            if (!AllocClipAlpha(newClip))
            {
                PushEmptyClip(w, h);
                return;
            }
            if (overlaps)
            {
                for (int y = iy0i; y < iy1i; y++)
                {
                    oldClip.Alpha.AsSpan((int)(y * oldClip.Stride) + ix0i, ix1i - ix0i)
                        .CopyTo(newClip.Alpha.AsSpan((int)(y * newClip.Stride) + ix0i));
                }
                newClip.MinX = (uint)ix0i;
                newClip.MinY = (uint)iy0i;
                newClip.MaxX = (uint)ix1i;
                newClip.MaxY = (uint)iy1i;
            }
        }
        else
        {
            newClip.IsRect = false;
            if (!AllocClipAlpha(newClip))
            {
                PushEmptyClip(w, h);
                return;
            }
            Span<float> qx = stackalloc float[4];
            Span<float> qy = stackalloc float[4];
            int ox = surf._extents.XOrigin, oy = surf._extents.YOrigin;
            for (int i = 0; i < 4; i++)
            {
                qx[i] = cx[i] - ox;
                qy[i] = cy[i] - oy;
            }
            newClip.MinX = w;
            newClip.MinY = h;
            newClip.MaxX = 0;
            newClip.MaxY = 0;
            if (overlaps)
            {
                Span<float> enx = stackalloc float[4];
                Span<float> eny = stackalloc float[4];
                Span<float> ed = stackalloc float[4];
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    float edx = qx[j] - qx[i], edy = qy[j] - qy[i];
                    enx[i] = edy;
                    eny[i] = -edx;
                    ed[i] = (enx[i] * qx[i]) + (eny[i] * qy[i]);
                }
                float area2 = 0f;
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) & 3;
                    area2 += (qx[i] * qy[j]) - (qx[j] * qy[i]);
                }
                bool ccw = area2 >= 0f;
                for (uint y = (uint)iy0i; y < (uint)iy1i; y++)
                {
                    int oldRow = (int)(y * oldClip.Stride);
                    for (uint x = (uint)ix0i; x < (uint)ix1i; x++)
                    {
                        float pxf = x + 0.5f, pyf = y + 0.5f;
                        bool inside = true;
                        for (int i = 0; i < 4; i++)
                        {
                            float d = (enx[i] * pxf) + (eny[i] * pyf);
                            if (ccw ? d > ed[i] : d < ed[i])
                            {
                                inside = false;
                                break;
                            }
                        }
                        byte a = inside ? (oldClip.IsRect ? (byte)255 : oldClip.Alpha[oldRow + (int)x]) : (byte)0;
                        newClip.Alpha[(int)((y * newClip.Stride) + x)] = a;
                        if (a != 0)
                        {
                            newClip.MinX = Math.Min(newClip.MinX, x);
                            newClip.MinY = Math.Min(newClip.MinY, y);
                            newClip.MaxX = Math.Max(newClip.MaxX, x + 1);
                            newClip.MaxY = Math.Max(newClip.MaxY, y + 1);
                        }
                    }
                }
            }
        }
        _clipStack.Add(newClip);
    }

    /// <summary>
    /// <c>hb_paint_push_clip_path_start</c>: returns the sink to draw a clip path into (in the current
    /// transform), or null; finish it with <see cref="PushClipPathEnd"/> and pop it with <see cref="PopClip"/>.
    /// </summary>
    public IGlyphOutlineSink? PushClipPathStart()
    {
        EnsureInitialized();
        if (_surfaceStack.Count == 0)
        {
            return null;
        }
        RasterDraw rdr = _clipRdr;
        PaintTransform t = CurrentEffectiveTransform;
        rdr.SetTransform(t.XX, t.YX, t.XY, t.YY, t.X0, t.Y0);
        RasterImage? surf = CurrentSurface;
        if (surf is not null)
        {
            AttachClipRdr(rdr, surf);
        }
        return rdr;
    }

    /// <summary><c>hb_paint_push_clip_path_end</c>: pushes the clip drawn since <see cref="PushClipPathStart"/>.</summary>
    public void PushClipPathEnd()
    {
        RasterImage? surf = CurrentSurface;
        if (surf is null)
        {
            return;
        }
        uint w = surf._extents.Width, h = surf._extents.Height;
        ReadbackBudget(_clipRdr);
        if (_budgetRemaining < 0)
        {
            _clipRdr.Clear();
            PushEmptyClip(w, h);
            return;
        }
        FinalizePathClip(_clipRdr, surf, w, h);
    }

    /// <inheritdoc/>
    public void PopClip()
    {
        if (_clipStack.Count == 0)
        {
            return;
        }
        RasterClip c = _clipStack[^1];
        _clipStack.RemoveAt(_clipStack.Count - 1);
        ReleaseClip(c);
    }

    /// <inheritdoc/>
    public void PushGroup()
    {
        EnsureInitialized();
        if (_pixelRemaining < 0)
        {
            return;
        }
        RasterImage? newSurf = TakeSurface();
        if (newSurf is null)
        {
            _pixelRemaining = -1;
            return;
        }
        if (!ChargeWork(newSurf.Painted.Area))
        {
            ReleaseSurface(newSurf);
            return;
        }
        newSurf.ClearPainted();
        _surfaceStack.Add(newSurf);
    }

    /// <inheritdoc/>
    public void PopGroup(CompositeMode mode)
    {
        if (_surfaceStack.Count < 2)
        {
            return;
        }
        RasterImage src = _surfaceStack[^1];
        _surfaceStack.RemoveAt(_surfaceStack.Count - 1);
        RasterImage dst = CurrentSurface!;
        RasterBox box = src.Painted;
        if (!RasterComposite.IgnoresClearSource(mode))
        {
            box.Add(dst.Painted);
        }
        if (ChargeWork(box.Area))
        {
            dst.CompositeFrom(src, mode, box);
            dst.Painted.Add(box);
        }
        ReleaseSurface(src);
    }

    private void PaintSolid(RasterImage surf, Color color, RasterImage? maskImg)
    {
        uint premul = ColorToPremulPixel(color);
        uint premulA = premul >> 24;
        RasterClip clip = CurrentClip;
        uint stride = surf._extents.Stride;
        if (clip.MinX >= clip.MaxX || clip.MinY >= clip.MaxY)
        {
            return;
        }
        if (premulA == 0)
        {
            return;
        }
        uint ix0 = clip.MinX, iy0 = clip.MinY, ix1 = clip.MaxX, iy1 = clip.MaxY;
        ReadOnlySpan<byte> maskBuf = default;
        RasterExtents maskExt = default;
        long maskX0 = 0, maskY0 = 0;
        if (maskImg is not null)
        {
            maskBuf = maskImg.Buffer;
            maskExt = maskImg._extents;
            if (!IntersectMask(surf, maskExt, clip, surf._extents.Width, surf._extents.Height,
                out maskX0, out maskY0, out ix0, out iy0, out ix1, out iy1))
            {
                return;
            }
        }
        if (!ChargeWork((long)(ix1 - ix0) * (iy1 - iy0)))
        {
            return;
        }
        MarkPainted(surf);
        int width = (int)surf._extents.Width;
        if (!clip.IsRect)
        {
            for (uint y = iy0; y < iy1; y++)
            {
                Span<uint> row = RasterPixel.Row(surf._buffer, (int)(y * stride), width);
                int clipRow = (int)(y * clip.Stride);
                int maskRow = maskImg is null ? -1 : (int)(uint)((long)y - maskY0) * (int)maskExt.Stride;
                int mx = (int)(uint)((long)ix0 - maskX0);
                for (uint x = ix0; x < ix1; x++)
                {
                    uint clipAlpha = clip.Alpha[clipRow + (int)x];
                    if (maskRow >= 0)
                    {
                        clipAlpha = RasterPixel.Div255(maskBuf[maskRow + mx++] * clipAlpha);
                    }
                    if (clipAlpha == 0)
                    {
                        continue;
                    }
                    if (clipAlpha == 255)
                    {
                        row[(int)x] = premulA == 255 ? RasterPixel.Store(premul)
                            : RasterPixel.Store(RasterPixel.SrcOver(premul, RasterPixel.Load(row[(int)x])));
                    }
                    else
                    {
                        uint src = RasterPixel.AlphaMul(premul, clipAlpha);
                        row[(int)x] = RasterPixel.Store(RasterPixel.SrcOver(src, RasterPixel.Load(row[(int)x])));
                    }
                }
            }
        }
        else if (maskImg is not null)
        {
            for (uint y = iy0; y < iy1; y++)
            {
                Span<uint> row = RasterPixel.Row(surf._buffer, (int)(y * stride), width);
                int maskRow = (int)(uint)((long)y - maskY0) * (int)maskExt.Stride;
                int mx = (int)(uint)((long)ix0 - maskX0);
                for (uint x = ix0; x < ix1; x++)
                {
                    uint maskAlpha = maskBuf[maskRow + mx++];
                    if (maskAlpha == 0)
                    {
                        continue;
                    }
                    uint src = RasterPixel.AlphaMul(premul, maskAlpha);
                    row[(int)x] = RasterPixel.Store(RasterPixel.SrcOver(src, RasterPixel.Load(row[(int)x])));
                }
            }
        }
        else
        {
            for (uint y = clip.MinY; y < clip.MaxY; y++)
            {
                Span<uint> row = RasterPixel.Row(surf._buffer, (int)(y * stride), width);
                for (uint x = clip.MinX; x < clip.MaxX; x++)
                {
                    row[(int)x] = RasterPixel.Store(RasterPixel.SrcOver(premul, RasterPixel.Load(row[(int)x])));
                }
            }
        }
    }

    /// <inheritdoc/>
    public void Color(bool isForeground, Color color)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null)
        {
            return;
        }
        PaintSolid(surf, color, null);
    }

    /// <summary><c>fill_glyph</c>: paints the glyph's outline mask with a solid color.</summary>
    public void FillGlyph(uint glyph, Font font, bool isForeground, Color color)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null)
        {
            return;
        }
        if (_budgetRemaining < 0 || CurrentClip.IsEmpty)
        {
            return;
        }
        RasterDraw rdr = _clipRdr;
        PaintTransform t = CurrentEffectiveTransform;
        rdr.SetTransform(t.XX, t.YX, t.XY, t.YY, t.X0, t.Y0);
        AttachClipRdr(rdr, surf);
        rdr.DrawGlyph(font, glyph);
        ReadbackBudget(rdr);
        if (!PrechargeWork(rdr.GetPixelWork()))
        {
            rdr.Clear();
            return;
        }
        RasterImage? maskImg = rdr.Render();
        if (maskImg is null)
        {
            return;
        }
        RasterExtents maskExt = maskImg._extents;
        if (ChargeWork((long)maskExt.Width * maskExt.Height))
        {
            PaintSolid(surf, color, maskImg);
        }
        rdr.RecycleImage(maskImg);
    }

    private static uint ImageSamples(float du, float dv)
    {
        float span = MathF.Sqrt((du * du) + (dv * dv));
        if (!(span > 2f))
        {
            return 1;
        }
        return (uint)HbFloat.Min(MathF.Ceiling(span * 0.5f), 16f);
    }

    private static uint SampleBilinearPremul(ReadOnlySpan<byte> src, uint width, uint height, float x, float y)
    {
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        int x1 = x0 + 1;
        int y1 = y0 + 1;
        if (x1 >= (int)width)
        {
            x1 = (int)width - 1;
        }
        if (y1 >= (int)height)
        {
            y1 = (int)height - 1;
        }
        float tx = x - x0;
        float ty = y - y0;
        float omtx = 1f - tx;
        float omty = 1f - ty;
        uint p00 = BinaryPrimitives.ReadUInt32LittleEndian(src[(int)((((long)y0 * width) + x0) * 4)..]);
        uint p10 = BinaryPrimitives.ReadUInt32LittleEndian(src[(int)((((long)y0 * width) + x1) * 4)..]);
        uint p01 = BinaryPrimitives.ReadUInt32LittleEndian(src[(int)((((long)y1 * width) + x0) * 4)..]);
        uint p11 = BinaryPrimitives.ReadUInt32LittleEndian(src[(int)((((long)y1 * width) + x1) * 4)..]);
        float w00 = omtx * omty, w10 = tx * omty, w01 = omtx * ty, w11 = tx * ty;
        float C(int shift) => (((p00 >> shift) & 0xff) * w00) + (((p10 >> shift) & 0xff) * w10) +
                              (((p01 >> shift) & 0xff) * w01) + (((p11 >> shift) & 0xff) * w11);
        float b = C(0), g = C(8), r = C(16), a = C(24);
        return (uint)(b + 0.5f) | ((uint)(g + 0.5f) << 8) | ((uint)(r + 0.5f) << 16) | ((uint)(a + 0.5f) << 24);
    }

    /// <inheritdoc/>
    public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
    {
        EnsureInitialized();
        if (_pixelRemaining < 0)
        {
            return false;
        }
        uint srcWidth = width, srcHeight = height;
        ReadOnlySpan<byte> srcData;
        bool rowsDown = false;
        RasterImage? decoded = null;
        if (format == PaintImageFormat.Bgra)
        {
            if (srcWidth == 0 || srcHeight == 0 || srcWidth > int.MaxValue || srcHeight > int.MaxValue)
            {
                return false;
            }
            ulong pixelCount = (ulong)srcWidth * srcHeight;
            if (pixelCount > ulong.MaxValue / 4)
            {
                return false;
            }
            if ((ulong)data.Length < pixelCount * 4)
            {
                return false;
            }
            srcData = data;
            rowsDown = true;
        }
        else if (format == PaintImageFormat.Png)
        {
            decoded = new RasterImage();
            if (!decoded.DeserializeFromPng(data, RasterDraw.MaxAutoDimension))
            {
                return false;
            }
            srcWidth = decoded._extents.Width;
            srcHeight = decoded._extents.Height;
            srcData = decoded.Buffer;
        }
        else
        {
            return false;
        }

        RasterImage? surf = CurrentSurface;
        if (surf is null || extents is not { } ext)
        {
            return false;
        }
        RasterClip clip = CurrentClip;
        PaintTransform t = CurrentEffectiveTransform;
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        if (MathF.Abs(det) < 1e-10f)
        {
            return false;
        }
        float invDet = 1f / det;
        float invXX = t.YY * invDet, invXY = -t.XY * invDet, invYX = -t.YX * invDet, invYY = t.XX * invDet;
        float invX0 = ((t.XY * t.Y0) - (t.YY * t.X0)) * invDet;
        float invY0 = ((t.YX * t.X0) - (t.XX * t.Y0)) * invDet;
        uint surfStride = surf._extents.Stride;
        int ox = surf._extents.XOrigin, oy = surf._extents.YOrigin;
        float imgX = ext.XBearing, imgY = ext.YBearing;
        float imgSx = (float)ext.Width / srcWidth;
        float imgSy = (float)ext.Height / srcHeight;
        if (MathF.Abs(imgSx) < 1e-10f || MathF.Abs(imgSy) < 1e-10f)
        {
            return false;
        }
        float imgX1 = imgX + (float)ext.Width;
        float imgY1 = imgY + (float)ext.Height;
        {
            uint clipW = clip.MaxX > clip.MinX ? clip.MaxX - clip.MinX : 0;
            uint clipH = clip.MaxY > clip.MinY ? clip.MaxY - clip.MinY : 0;
            if (!ChargeWork(((long)clipW * clipH) + ((long)srcWidth * srcHeight)))
            {
                return false;
            }
        }
        MarkPainted(surf);
        uint nx = ImageSamples(invXX / imgSx, invYX / imgSy);
        uint ny = ImageSamples(invXY / imgSx, invYY / imgSy);
        float marginU = 0.5f * (MathF.Abs(invXX) + MathF.Abs(invXY)) / MathF.Abs(imgSx);
        float marginV = 0.5f * (MathF.Abs(invYX) + MathF.Abs(invYY)) / MathF.Abs(imgSy);
        long gridSamples = 0;
        int surfWidth = (int)surf._extents.Width;

        bool ImageAt(ReadOnlySpan<byte> srcData, float gx, float gy, out uint srcPx)
        {
            srcPx = 0;
            if (nx * ny > 1)
            {
                float u0 = (gx - imgX) / imgSx;
                float v0 = (gy - imgY) / imgSy;
                if (!(u0 >= -marginU && v0 >= -marginV && u0 <= (float)srcWidth + marginU && v0 <= (float)srcHeight + marginV))
                {
                    return false;
                }
                gridSamples += (long)nx * ny;
            }
            float b = 0f, g = 0f, r = 0f, a = 0f;
            bool any = false;
            for (uint j = 0; j < ny; j++)
            {
                float fy = (((float)j + 0.5f) / (float)ny) - 0.5f;
                for (uint i = 0; i < nx; i++)
                {
                    float fx = (((float)i + 0.5f) / (float)nx) - 0.5f;
                    float x = gx + (invXX * fx) + (invXY * fy);
                    float y = gy + (invYX * fx) + (invYY * fy);
                    float u = (x - imgX) / imgSx;
                    float v = (y - imgY) / imgSy;
                    if (!float.IsFinite(u) || !float.IsFinite(v) || u < 0f || v < 0f ||
                        (x - imgX1) * imgSx >= 0f || (y - imgY1) * imgSy >= 0f)
                    {
                        continue;
                    }
                    float ix = HbFloat.Clamp(u - 0.5f, 0f, (float)(srcWidth - 1));
                    float iy = HbFloat.Clamp(rowsDown ? v - 0.5f : (float)srcHeight - 0.5f - v, 0f, (float)(srcHeight - 1));
                    uint p = SampleBilinearPremul(srcData, srcWidth, srcHeight, ix, iy);
                    if (nx * ny == 1)
                    {
                        srcPx = p;
                        return true;
                    }
                    b += (float)(p & 0xff);
                    g += (float)((p >> 8) & 0xff);
                    r += (float)((p >> 16) & 0xff);
                    a += (float)(p >> 24);
                    any = true;
                }
            }
            if (!any)
            {
                return false;
            }
            float scale = 1f / (float)(nx * ny);
            srcPx = (uint)((b * scale) + 0.5f) | ((uint)((g * scale) + 0.5f) << 8) |
                    ((uint)((r * scale) + 0.5f) << 16) | ((uint)((a * scale) + 0.5f) << 24);
            return true;
        }

        bool ChargeGridSamples()
        {
            if (gridSamples == 0)
            {
                return true;
            }
            bool charged = ChargeWork(gridSamples);
            gridSamples = 0;
            return charged && _pixelRemaining >= 0;
        }

        for (uint py = clip.MinY; py < clip.MaxY; py++)
        {
            Span<uint> row = RasterPixel.Row(surf._buffer, (int)(py * surfStride), surfWidth);
            int clipRow = (int)(py * clip.Stride);
            float gx = (invXX * ((float)((long)clip.MinX + ox) + 0.5f)) + (invXY * ((float)((long)py + oy) + 0.5f)) + invX0;
            float gy = (invYX * ((float)((long)clip.MinX + ox) + 0.5f)) + (invYY * ((float)((long)py + oy) + 0.5f)) + invY0;
            for (uint px = clip.MinX; px < clip.MaxX; px++, gx += invXX, gy += invYX)
            {
                uint clipAlpha = 255;
                if (!clip.IsRect)
                {
                    clipAlpha = clip.Alpha[clipRow + (int)px];
                    if (clipAlpha == 0)
                    {
                        continue;
                    }
                }
                if (!ImageAt(srcData, gx, gy, out uint srcPx))
                {
                    continue;
                }
                if (!clip.IsRect)
                {
                    srcPx = RasterPixel.AlphaMul(srcPx, clipAlpha);
                }
                row[(int)px] = RasterPixel.Store(RasterPixel.SrcOver(srcPx, RasterPixel.Load(row[(int)px])));
            }
            if (!ChargeGridSamples())
            {
                break;
            }
        }
        GC.KeepAlive(decoded);
        return true;
    }

    // ---- Gradients.

    private static float ReflectGradientT(float t)
    {
        t = MathF.Abs(t) % 2f;
        return t > 1f ? 2f - t : t;
    }

    private static uint EvaluateColorLine(ReadOnlySpan<ColorStop> stops, float t, PaintExtend extend)
    {
        int len = stops.Length;
        if (len == 0)
        {
            return 0;
        }
        if (len == 1)
        {
            return ColorToPremulPixel(stops[0].Color);
        }
        if (!float.IsFinite(t))
        {
            t = 0f;
        }
        if (extend == PaintExtend.Pad)
        {
            t = HbFloat.Clamp(t, 0f, 1f);
        }
        else if (extend == PaintExtend.Repeat)
        {
            t -= MathF.Floor(t);
        }
        else
        {
            t = ReflectGradientT(t);
        }
        if (t <= stops[0].Offset)
        {
            return ColorToPremulPixel(stops[0].Color);
        }
        if (t >= stops[len - 1].Offset)
        {
            return ColorToPremulPixel(stops[len - 1].Color);
        }
        int i;
        for (i = 0; i < len - 1; i++)
        {
            if (t < stops[i + 1].Offset)
            {
                break;
            }
        }
        float range = stops[i + 1].Offset - stops[i].Offset;
        float k = range > 0f ? (t - stops[i].Offset) / range : 0f;
        Color c0 = stops[i].Color, c1 = stops[i + 1].Color;
        float a0 = c0.Alpha / 255f;
        float r0 = c0.Red / 255f * a0;
        float g0 = c0.Green / 255f * a0;
        float b0 = c0.Blue / 255f * a0;
        float a1 = c1.Alpha / 255f;
        float r1 = c1.Red / 255f * a1;
        float g1 = c1.Green / 255f * a1;
        float b1 = c1.Blue / 255f * a1;
        float a = a0 + (k * (a1 - a0));
        float r = r0 + (k * (r1 - r0));
        float g = g0 + (k * (g1 - g0));
        float b = b0 + (k * (b1 - b0));
        uint pa = (byte)(uint)((a * 255f) + 0.5f);
        uint pr = (byte)(uint)((r * 255f) + 0.5f);
        uint pg = (byte)(uint)((g * 255f) + 0.5f);
        uint pb = (byte)(uint)((b * 255f) + 0.5f);
        return pb | (pg << 8) | (pr << 16) | (pa << 24);
    }

    private static float NormalizeGradientT(float t, PaintExtend extend)
    {
        if (!float.IsFinite(t))
        {
            return 0f;
        }
        if (extend == PaintExtend.Pad)
        {
            return HbFloat.Clamp(t, 0f, 1f);
        }
        if (extend == PaintExtend.Repeat)
        {
            t -= MathF.Floor(t);
            return t < 0f ? t + 1f : t;
        }
        return ReflectGradientT(t);
    }

    private static void BuildGradientLut(ReadOnlySpan<ColorStop> stops, Span<uint> lut)
    {
        for (int i = 0; i < GradientLutSize; i++)
        {
            float t = (float)i / (GradientLutSize - 1);
            lut[i] = EvaluateColorLine(stops, t, PaintExtend.Pad);
        }
    }

    private static uint LookupGradientLut(ReadOnlySpan<uint> lut, float t, PaintExtend extend)
    {
        float u = NormalizeGradientT(t, extend);
        u = !float.IsFinite(u) ? 0f : HbFloat.Clamp(u, 0f, 1f);
        uint idx = (uint)((u * (GradientLutSize - 1)) + 0.5f);
        return lut[(int)idx];
    }

    /// <summary>The per-pixel parameter of a gradient, as each kind computes it.</summary>
    private interface IGradientT
    {
        bool T(float gx, float gy, out float t);
    }

    private readonly struct LinearT(float gx0, float gy0, float dx, float dy, float invDenom) : IGradientT
    {
        public bool T(float gx, float gy, out float t)
        {
            t = (((gx - gx0) * dx) + ((gy - gy0) * dy)) * invDenom;
            return true;
        }
    }

    private readonly struct RadialT(float cx0, float cy0, float cr0, float cdx, float cdy, float dr, float a) : IGradientT
    {
        public bool T(float gx, float gy, out float t)
        {
            float dpx = gx - cx0, dpy = gy - cy0;
            float b = -2f * ((dpx * cdx) + (dpy * cdy) + (cr0 * dr));
            float c = (dpx * dpx) + (dpy * dpy) - (cr0 * cr0);
            return RadialGradientT(a, b, c, cr0, dr, out t);
        }
    }

    private readonly struct SweepT(float cx, float cy, float a0, float invAngleRange) : IGradientT
    {
        public bool T(float gx, float gy, out float t)
        {
            float angle = MathF.Atan2(gy - cy, gx - cx);
            if (angle < 0)
            {
                angle += HbFloat.TwoPi;
            }
            t = (angle - a0) * invAngleRange;
            return true;
        }
    }

    private static bool RadialGradientT(float a, float b, float c, float r0, float dr, out float t)
    {
        t = 0;
        if (MathF.Abs(a) > 1e-10f)
        {
            float disc = (b * b) - (4f * a * c);
            if (disc < 0f)
            {
                return false;
            }
            float sq = MathF.Sqrt(disc);
            float t1 = (-b + sq) / (2f * a);
            float t2 = (-b - sq) / (2f * a);
            if (t1 < t2)
            {
                (t1, t2) = (t2, t1);
            }
            if (r0 + (t1 * dr) >= 0f)
            {
                t = t1;
            }
            else if (r0 + (t2 * dr) >= 0f)
            {
                t = t2;
            }
            else
            {
                return false;
            }
            return true;
        }
        if (MathF.Abs(b) < 1e-10f)
        {
            return false;
        }
        t = -c / b;
        return r0 + (t * dr) >= 0f;
    }

    /// <summary>The pixel loops shared by the three gradients.</summary>
    private void FillGradient<TGrad>(RasterImage surf, RasterClip clip, in PaintTransform t, ReadOnlySpan<ColorStop> stops,
        PaintExtend extend, bool useLut, ReadOnlySpan<uint> lut, TGrad grad)
        where TGrad : IGradientT
    {
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        float invDet = 1f / det;
        float invXX = t.YY * invDet, invXY = -t.XY * invDet, invYX = -t.YX * invDet, invYY = t.XX * invDet;
        float invX0 = ((t.XY * t.Y0) - (t.YY * t.X0)) * invDet;
        float invY0 = ((t.YX * t.X0) - (t.XX * t.Y0)) * invDet;
        uint stride = surf._extents.Stride;
        int ox = surf._extents.XOrigin, oy = surf._extents.YOrigin;
        int width = (int)surf._extents.Width;
        for (uint py = clip.MinY; py < clip.MaxY; py++)
        {
            Span<uint> row = RasterPixel.Row(surf._buffer, (int)(py * stride), width);
            int clipRow = (int)(py * clip.Stride);
            float gx = (invXX * ((float)((long)clip.MinX + ox) + 0.5f)) + (invXY * ((float)((long)py + oy) + 0.5f)) + invX0;
            float gy = (invYX * ((float)((long)clip.MinX + ox) + 0.5f)) + (invYY * ((float)((long)py + oy) + 0.5f)) + invY0;
            for (uint px = clip.MinX; px < clip.MaxX; px++)
            {
                uint clipAlpha = 255;
                if (!clip.IsRect)
                {
                    clipAlpha = clip.Alpha[clipRow + (int)px];
                    if (clipAlpha == 0)
                    {
                        gx += invXX;
                        gy += invYX;
                        continue;
                    }
                }
                if (!grad.T(gx, gy, out float gt))
                {
                    gx += invXX;
                    gy += invYX;
                    continue;
                }
                uint src = useLut ? LookupGradientLut(lut, gt, extend) : EvaluateColorLine(stops, gt, extend);
                if (!clip.IsRect)
                {
                    src = RasterPixel.AlphaMul(src, clipAlpha);
                }
                row[(int)px] = RasterPixel.Store(RasterPixel.SrcOver(src, RasterPixel.Load(row[(int)px])));
                gx += invXX;
                gy += invYX;
            }
        }
    }

    /// <inheritdoc/>
    public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null || !FetchColorStops(colorLine) || !PaintHelpers.GiveLength(_scratchColorStops, colorLine.Extend))
        {
            return;
        }
        Span<ColorStop> stops = _scratchColorStops.Span;
        PaintHelpers.NormalizeColorLine(stops, out float mn, out float mx);
        PaintExtend extend = colorLine.Extend;
        RasterClip clip = CurrentClip;
        uint clipW = clip.MaxX > clip.MinX ? clip.MaxX - clip.MinX : 0;
        uint clipH = clip.MaxY > clip.MinY ? clip.MaxY - clip.MinY : 0;
        if (!ChargeWork((long)clipW * clipH))
        {
            return;
        }
        MarkPainted(surf);
        bool useLut = (ulong)clipW * clipH >= GradientLutMinPixels;
        Span<uint> lut = stackalloc uint[GradientLutSize];
        if (useLut)
        {
            BuildGradientLut(stops, lut);
        }
        PaintHelpers.ReduceLinearAnchors(x0, y0, x1, y1, x2, y2, out float lx0, out float ly0, out float lx1, out float ly1);
        float gx0 = lx0 + (mn * (lx1 - lx0));
        float gy0 = ly0 + (mn * (ly1 - ly0));
        float gx1 = lx0 + (mx * (lx1 - lx0));
        float gy1 = ly0 + (mx * (ly1 - ly0));
        PaintTransform t = CurrentEffectiveTransform;
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        if (MathF.Abs(det) < 1e-10f)
        {
            return;
        }
        float dx = gx1 - gx0, dy = gy1 - gy0;
        float denom = (dx * dx) + (dy * dy);
        if (denom < 1e-10f)
        {
            return;
        }
        FillGradient(surf, clip, t, stops, extend, useLut, lut, new LinearT(gx0, gy0, dx, dy, 1f / denom));
    }

    /// <inheritdoc/>
    public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null || !FetchColorStops(colorLine) || !PaintHelpers.GiveLength(_scratchColorStops, colorLine.Extend))
        {
            return;
        }
        Span<ColorStop> stops = _scratchColorStops.Span;
        PaintHelpers.NormalizeColorLine(stops, out float mn, out float mx);
        PaintExtend extend = colorLine.Extend;
        RasterClip clip = CurrentClip;
        uint clipW = clip.MaxX > clip.MinX ? clip.MaxX - clip.MinX : 0;
        uint clipH = clip.MaxY > clip.MinY ? clip.MaxY - clip.MinY : 0;
        if (!ChargeWork((long)clipW * clipH))
        {
            return;
        }
        MarkPainted(surf);
        bool useLut = (ulong)clipW * clipH >= GradientLutMinPixels;
        Span<uint> lut = stackalloc uint[GradientLutSize];
        if (useLut)
        {
            BuildGradientLut(stops, lut);
        }
        float cx0 = x0 + (mn * (x1 - x0));
        float cy0 = y0 + (mn * (y1 - y0));
        float cr0 = r0 + (mn * (r1 - r0));
        float cx1 = x0 + (mx * (x1 - x0));
        float cy1 = y0 + (mx * (y1 - y0));
        float cr1 = r0 + (mx * (r1 - r0));
        PaintTransform t = CurrentEffectiveTransform;
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        if (MathF.Abs(det) < 1e-10f)
        {
            return;
        }
        float cdx = cx1 - cx0, cdy = cy1 - cy0;
        float dr = cr1 - cr0;
        float a = (cdx * cdx) + (cdy * cdy) - (dr * dr);
        if (cr0 == 0f && dr == 0f)
        {
            return;
        }
        FillGradient(surf, clip, t, stops, extend, useLut, lut, new RadialT(cx0, cy0, cr0, cdx, cdy, dr, a));
    }

    /// <inheritdoc/>
    public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
    {
        EnsureInitialized();
        RasterImage? surf = CurrentSurface;
        if (surf is null || !FetchColorStops(colorLine))
        {
            return;
        }
        Span<ColorStop> stops = _scratchColorStops.Span;
        int len = stops.Length;
        PaintHelpers.NormalizeColorLine(stops, out float mn, out float mx);
        PaintExtend extend = colorLine.Extend;
        RasterClip clip = CurrentClip;
        uint clipW = clip.MaxX > clip.MinX ? clip.MaxX - clip.MinX : 0;
        uint clipH = clip.MaxY > clip.MinY ? clip.MaxY - clip.MinY : 0;
        if (!ChargeWork((long)clipW * clipH))
        {
            return;
        }
        float a0 = startAngle + (mn * (endAngle - startAngle));
        float a1 = startAngle + (mx * (endAngle - startAngle));
        float angleRange = a1 - a0;
        if (MathF.Abs(angleRange) < 1e-10f)
        {
            if (extend != PaintExtend.Pad || len == 0)
            {
                return;
            }
            if (len > 1)
            {
                Color first = stops[0].Color, last = stops[len - 1].Color;
                bool reversed = endAngle < startAngle;
                stops[0] = stops[0] with { Offset = 0f, Color = reversed ? last : first };
                stops[1] = stops[1] with { Offset = 1f, Color = reversed ? first : last };
                len = 2;
                stops = stops[..2];
            }
            angleRange = 1e-6f;
        }
        MarkPainted(surf);
        bool useLut = (ulong)clipW * clipH >= GradientLutMinPixels;
        Span<uint> lut = stackalloc uint[GradientLutSize];
        if (useLut)
        {
            BuildGradientLut(stops, lut);
        }
        PaintTransform t = CurrentEffectiveTransform;
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        if (MathF.Abs(det) < 1e-10f || MathF.Abs(angleRange) < 1e-10f)
        {
            return;
        }
        FillGradient(surf, clip, t, stops, extend, useLut, lut, new SweepT(x0, y0, a0, 1f / angleRange));
    }

    /// <inheritdoc/>
    public bool CustomPaletteColor(uint colorIndex, out Color color)
    {
        if (_customPalette is not null && _customPalette.TryGetValue(colorIndex, out color))
        {
            return true;
        }
        color = default;
        return false;
    }
}
