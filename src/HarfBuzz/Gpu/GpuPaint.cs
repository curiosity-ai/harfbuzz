// Port of hb-gpu-paint.cc / hb-gpu-paint.hh: the color-glyph encoder of hb-gpu. It turns a paint
// tree (COLRv0 layers or a COLRv1 paint graph, visited through the paint callbacks) into a flat op
// stream with clip outlines (Slug draw blobs) and gradient parameter blobs, all in one RGBA16I blob
// that the hb-gpu paint fragment shader interprets per pixel.
//
// Blob layout (texel = RGBA16I, offsets in texels from the blob start):
//   texel 0: ext_min_x, ext_min_y, ext_max_x, ext_max_y   (font units)
//   texel 1: num_ops, ops_offset (= 2), x_scale, y_scale
//   ops: LAYER_SOLID (3 texels), LAYER_GRADIENT (3), PUSH_GROUP (1), POP_GROUP (1, aux = composite mode)
//   sub-payloads: clip outlines (exactly hb_gpu_draw_encode's format) and gradient parameters.
using System.Runtime.InteropServices;

namespace HarfBuzz.Gpu;

/// <summary>
/// The GPU color-glyph encoder (<c>hb_gpu_paint_t</c>): accumulates a glyph's paint through its
/// <see cref="IPaintFuncs"/> callbacks (normally from <see cref="PaintGlyph"/>) and encodes it with
/// <see cref="Encode(out GlyphExtents)"/> into a blob for the hb-gpu paint fragment shader
/// (<see cref="GpuShaders.GetPaintSource"/>), which returns premultiplied RGBA.
/// </summary>
/// <remarks>
/// Palette colors and custom overrides are baked into the blob when it is encoded; colors the font marks
/// as the foreground are left to the shader's foreground parameter. Monochrome glyphs are painted as one
/// foreground layer. Clip rectangles are not encoded (except as the shape of a layer that has no other
/// clip), images are not supported (the encode fails), groups nest at most 4 deep and a layer is clipped
/// by at most 3 outlines.
/// </remarks>
public sealed class GpuPaint : IPaintFuncs, IPaintBudget
{
    private const short OpLayerSolid = 0;
    private const short OpLayerGradient = 1;
    private const short OpPushGroup = 2;
    private const short OpPopGroup = 3;

    private const int MaxOps = 0x7fff;          // num_ops is i16 in the blob header
    private const int MaxGroupDepth = 4;        // HB_GPU_PAINT_GROUP_DEPTH in the fragment shader
    private const int MaxClipDepth = 3;         // the shader intersects up to 3 clip outlines per layer
    private const int MaxSubBlobs = 1024;       // bound clip-glyph rasterizations per paint walk
    private const int MaxSubBytes = 64 << 20;   // HB_GPU_PAINT_MAX_SUB_BYTES
    private const int ClipEmpty = -2;           // a clip whose outline has no ink

    private const short FlagIsForeground = 0x0001;
    private const short FlagHasClip2 = 0x0100;
    private const short FlagHasClip3 = 0x0200;

    private struct PendingClip
    {
        public uint Glyph;
        public Font? Font;
        public PaintTransform Transform;
        public int SubBlobIndex;
        public int ExtX0, ExtY0, ExtX1, ExtY1;
    }

    private struct RootRect
    {
        public float XMin, YMin, XMax, YMax;
        public PaintTransform Transform;
    }

    // Persistent configuration.
    private uint _palette;
    private Dictionary<uint, Color>? _customPalette;
    private int _xScale, _yScale;
    private long _budget = GpuBudget.Default;

    // Accumulator state.
    private PaintTransform _curTransform = PaintTransform.Identity;
    private PaintTransform[] _transformStack = new PaintTransform[8];
    private int _transformDepth;

    private short[] _ops = new short[64];
    private int _opsLength;
    private int _numOps;

    private byte[] _subData = new byte[256];
    private int _subBytes;
    private int[] _subOffsets = new int[8];
    private int[] _subLengths = new int[8];
    private int _subCount;

    private int _groupDepth;
    private long _budgetRemaining = GpuBudget.Glyph;

    private readonly PendingClip[] _clipStack = new PendingClip[MaxClipDepth];
    private int _clipDepth;
    private readonly int[] _rectClips = new int[MaxClipDepth + 1];
    private readonly RootRect[] _rootRects = new RootRect[4];
    private PaintTransform _pendingClipPathTransform;
    private bool _pendingClipPath;
    private bool _unsupported;

    private int _extMinX = 0x7fffffff;
    private int _extMinY = 0x7fffffff;
    private int _extMaxX = -0x7fffffff;
    private int _extMaxY = -0x7fffffff;

    private GpuDraw? _scratchDraw;
    private ColorStop[] _stopsScratch = new ColorStop[16];
    private int _stopsCount;
    private short[] _gradScratch = new short[64];
    private int[] _subOffsetScratch = new int[8];

    private GpuBlob? _recycled;

    /// <summary>Creates an encoder (<c>hb_gpu_paint_create_or_fail</c>).</summary>
    public GpuPaint()
    {
    }

    // ---- Configuration.

    /// <summary>The CPAL palette painted with (<c>hb_gpu_paint_set_palette</c>); kept across encodes.</summary>
    public uint Palette
    {
        get => _palette;
        set => _palette = value;
    }

    /// <summary>Removes every custom palette override (<c>hb_gpu_paint_clear_custom_palette_colors</c>).</summary>
    public void ClearCustomPaletteColors() => _customPalette?.Clear();

    /// <summary>Overrides palette entry <paramref name="colorIndex"/> (<c>hb_gpu_paint_set_custom_palette_color</c>).</summary>
    public void SetCustomPaletteColor(uint colorIndex, Color color)
    {
        _customPalette ??= [];
        _customPalette[colorIndex] = color;
    }

    /// <summary>The font scale embedded in the blob (<c>hb_gpu_paint_set_scale</c>); <see cref="PaintGlyph"/> sets it from the font.</summary>
    public void SetScale(int xScale, int yScale)
    {
        _xScale = xScale;
        _yScale = yScale;
    }

    /// <summary><c>hb_gpu_paint_get_scale</c>.</summary>
    public (int X, int Y) Scale => (_xScale, _yScale);

    /// <summary>
    /// The work budget of one paint session (<c>hb_paint_set_budget</c>), shared by the paint-graph
    /// walk, the clip outlines and the clip texels the shader walks per layer.
    /// </summary>
    public void SetBudget(long budget)
    {
        if (budget < 0 && budget != GpuBudget.Default)
        {
            budget = 0;
        }
        _budget = budget;
        RechargeBudget();
    }

    /// <summary>The budget set (<c>hb_paint_get_budget</c>).</summary>
    public long Budget => _budget;

    /// <summary>What is left of the budget (<c>hb_paint_get_budget_remaining</c>).</summary>
    public long BudgetRemaining => _budgetRemaining;

    internal ref long BudgetRemainingRef => ref _budgetRemaining;

    ref long IPaintBudget.PaintBudgetRemaining() => ref _budgetRemaining;

    private void RechargeBudget() =>
        _budgetRemaining = _budget == GpuBudget.Default ? GpuBudget.Glyph : _budget;

    // ---- Paint.

    /// <summary>
    /// Sets the scale from <paramref name="font"/> and paints <paramref name="glyph"/> into the encoder,
    /// falling back to one foreground layer for a glyph without color data (<c>hb_gpu_paint_glyph</c>).
    /// </summary>
    public void PaintGlyph(Font font, uint glyph)
    {
        ArgumentNullException.ThrowIfNull(font);
        (int xs, int ys) = font.Scale;
        SetScale(xs, ys);
        GpuPaint self = this;
        // The foreground's color is not baked (is_foreground routes to the shader's foreground);
        // its alpha is opaque so baked colors carry only the paint tree's alpha.
        font.PaintGlyph(glyph, ref self, _palette, HarfBuzz.Color.FromBgra(0, 0, 0, 0xff));
    }

    /// <summary>
    /// <see cref="PaintGlyph"/> without the monochrome fallback (<c>hb_gpu_paint_glyph_or_fail</c>):
    /// false when the glyph has no color data.
    /// </summary>
    public bool TryPaintGlyph(Font font, uint glyph)
    {
        ArgumentNullException.ThrowIfNull(font);
        (int xs, int ys) = font.Scale;
        SetScale(xs, ys);
        GpuPaint self = this;
        return font.TryPaintGlyph(glyph, ref self, _palette, HarfBuzz.Color.FromBgra(0, 0, 0, 0xff));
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

    /// <inheritdoc/>
    public bool ColorGlyph(uint glyph, Font font) => false;

    /// <inheritdoc/>
    public void PushClipGlyph(uint glyph, Font font)
    {
        if (_clipDepth >= MaxClipDepth)
        {
            _unsupported = true;
            _clipDepth++;
            return;
        }
        _clipStack[_clipDepth] = new PendingClip { Glyph = glyph, Font = font, Transform = _curTransform, SubBlobIndex = -1 };
        _clipDepth++;
    }

    /// <inheritdoc/>
    public void PopClip()
    {
        // A rectangle clip pushed at this depth is popped before the glyph/path clip below it.
        ref int rects = ref _rectClips[Math.Min(_clipDepth, MaxClipDepth)];
        if (rects != 0)
        {
            rects--;
            return;
        }
        if (_clipDepth > 0)
        {
            _clipDepth--;
        }
    }

    /// <summary>
    /// Clip rectangles are not encoded: only counted, so that their pop does not pop the clip below,
    /// and remembered outside every other clip as the shape of a layer that has none.
    /// </summary>
    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
    {
        if (_clipDepth == 0 && _rectClips[0] < _rootRects.Length)
        {
            _rootRects[_rectClips[0]] = new RootRect { XMin = xMin, YMin = yMin, XMax = xMax, YMax = yMax, Transform = _curTransform };
        }
        _rectClips[Math.Min(_clipDepth, MaxClipDepth)]++;
    }

    /// <summary>
    /// Starts an arbitrary-path clip (<c>push_clip_path_start</c>): draw the path into the returned sink
    /// and call <see cref="PushClipPathEnd"/>. Null when the clip stack is full.
    /// </summary>
    public IGlyphOutlineSink? PushClipPathStart()
    {
        if (_clipDepth >= MaxClipDepth)
        {
            _unsupported = true;
            return null;
        }
        _scratchDraw ??= new GpuDraw();
        _scratchDraw.Clear();
        // Seed the scratch encoder's budget from the session's remainder; read back at the end.
        _scratchDraw.SetBudget(_budgetRemaining);
        _scratchDraw.SetScale(_xScale, _yScale);
        _pendingClipPathTransform = _curTransform;
        _pendingClipPath = true;
        return _scratchDraw;
    }

    /// <summary>Commits the path drawn since <see cref="PushClipPathStart"/> as a clip (<c>push_clip_path_end</c>).</summary>
    public void PushClipPathEnd()
    {
        if (!_pendingClipPath)
        {
            return;
        }
        _pendingClipPath = false;
        GpuDraw scratch = _scratchDraw!;
        _budgetRemaining = scratch.BudgetRemaining;

        GpuBlob? blob = scratch.Encode(out GlyphExtents ext);
        bool empty = blob is not null && blob.Length == 0;
        if (blob is null || (!empty && !PushSubBlob(blob.Data)))
        {
            scratch.RecycleBlob(blob);
            _unsupported = true;
            return;
        }
        int idx = empty ? ClipEmpty : _subCount - 1;
        scratch.RecycleBlob(blob);

        if (_clipDepth >= MaxClipDepth)
        {
            _unsupported = true;
            _clipDepth++;
            return;
        }
        int x0 = ext.XBearing;
        int x1 = SaturateAdd(ext.XBearing, ext.Width);
        int y0 = ext.YBearing;
        int y1 = SaturateAdd(ext.YBearing, ext.Height);
        _clipStack[_clipDepth] = new PendingClip
        {
            Glyph = uint.MaxValue,
            Font = null,
            Transform = _pendingClipPathTransform,
            SubBlobIndex = idx,
            ExtX0 = Math.Min(x0, x1),
            ExtY0 = Math.Min(y0, y1),
            ExtX1 = Math.Max(x0, x1),
            ExtY1 = Math.Max(y0, y1),
        };
        _clipDepth++;
    }

    /// <inheritdoc/>
    public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        // hb_paint_funcs_t::push_transform turns -0 translations into +0.
        if (dx == 0f)
        {
            dx = 0f;
        }
        if (dy == 0f)
        {
            dy = 0f;
        }
        if (_transformDepth == _transformStack.Length)
        {
            Array.Resize(ref _transformStack, _transformStack.Length * 2);
        }
        _transformStack[_transformDepth++] = _curTransform;
        _curTransform = _curTransform.Multiply(new PaintTransform(xx, yx, xy, yy, dx, dy));
    }

    /// <inheritdoc/>
    public void PopTransform()
    {
        if (_transformDepth == 0)
        {
            return;
        }
        _curTransform = _transformStack[--_transformDepth];
    }

    /// <inheritdoc/>
    public void PushGroup()
    {
        _groupDepth++;
        if (_groupDepth > MaxGroupDepth)
        {
            _unsupported = true;
            return;
        }
        EmitControlOp(OpPushGroup, 0);
    }

    /// <inheritdoc/>
    public void PopGroup(CompositeMode mode)
    {
        bool wasInRange = _groupDepth <= MaxGroupDepth;
        if (_groupDepth > 0)
        {
            _groupDepth--;
        }
        if (wasInRange)
        {
            EmitControlOp(OpPopGroup, (short)mode);
        }
    }

    /// <summary>Images cannot be encoded: marks the paint unsupported, so the encode fails.</summary>
    public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
    {
        _unsupported = true;
        return false;
    }

    /// <inheritdoc/>
    public void Color(bool isForeground, Color color) => EmitSolid(isForeground, color);

    /// <inheritdoc/>
    public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) =>
        EmitLinear(colorLine, x0, y0, x1, y1, x2, y2);

    /// <inheritdoc/>
    public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) =>
        EmitRadial(colorLine, x0, y0, r0, x1, y1, r1);

    /// <inheritdoc/>
    public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) =>
        EmitSweep(colorLine, x0, y0, startAngle, endAngle);

    // ---- Helpers.

    private static int SaturateAdd(int a, int b)
    {
        long s = (long)a + b;
        return (int)Math.Clamp(s, int.MinValue, int.MaxValue);
    }

    private static int SaturateSub(int a, int b)
    {
        long s = (long)a - b;
        return (int)Math.Clamp(s, int.MinValue, int.MaxValue);
    }

    private bool PushSubBlob(ReadOnlySpan<byte> data)
    {
        int len = data.Length;
        if (len > MaxSubBytes - _subBytes)
        {
            return false;
        }
        if (_subBytes + len > _subData.Length)
        {
            Array.Resize(ref _subData, Math.Max(_subBytes + len, _subData.Length * 2));
        }
        if (_subCount == _subOffsets.Length)
        {
            Array.Resize(ref _subOffsets, _subCount * 2);
            Array.Resize(ref _subLengths, _subCount * 2);
        }
        data.CopyTo(_subData.AsSpan(_subBytes));
        _subOffsets[_subCount] = _subBytes;
        _subLengths[_subCount] = len;
        _subCount++;
        _subBytes += len;
        return true;
    }

    private Span<short> GrowOps(int count)
    {
        if (_opsLength + count > _ops.Length)
        {
            Array.Resize(ref _ops, Math.Max(_opsLength + count, _ops.Length * 2));
        }
        Span<short> o = _ops.AsSpan(_opsLength, count);
        _opsLength += count;
        return o;
    }

    private void EmitControlOp(short opType, short aux)
    {
        if (_numOps >= MaxOps)
        {
            _unsupported = true;
            return;
        }
        Span<short> o = GrowOps(4);
        o[0] = opType;
        o[1] = aux;
        o[2] = 0;
        o[3] = 0;
        _numOps++;
    }

    /// <summary>Quantizes a byte 0..255 to signed Q15 0..32767.</summary>
    private static short ColorToQ15(uint v) => (short)(((v * 32767u) + 127u) / 255u);

    private static void ColorToQ15Rgba(Color color, Span<short> o)
    {
        o[0] = ColorToQ15(color.Red);
        o[1] = ColorToQ15(color.Green);
        o[2] = ColorToQ15(color.Blue);
        o[3] = ColorToQ15(color.Alpha);
    }

    private static short ClampI16(float v)
    {
        if (v <= -32768f)
        {
            return -32768;
        }
        if (v >= 32767f)
        {
            return 32767;
        }
        if (float.IsNaN(v))
        {
            return 0;
        }
        return (short)v;
    }

    /// <summary>The inverse of the transform's linear part as i16 Q10, row-major.</summary>
    private static void LinvQ10(in PaintTransform t, Span<short> o)
    {
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        float inv = MathF.Abs(det) > 1e-12f ? 1.0f / det : 0.0f;
        o[0] = ClampI16(t.YY * inv * 1024f);
        o[1] = ClampI16(-t.XY * inv * 1024f);
        o[2] = ClampI16(-t.YX * inv * 1024f);
        o[3] = ClampI16(t.XX * inv * 1024f);
    }

    /// <summary><c>hb_transform_t::transform_point</c>, in its evaluation order.</summary>
    private static void TransformPoint(in PaintTransform t, ref float x, ref float y)
    {
        float nx = t.X0 + (t.XX * x) + (t.XY * y);
        float ny = t.Y0 + (t.YX * x) + (t.YY * y);
        x = nx;
        y = ny;
    }

    /// <summary>The transforming pen: applies a transform to each outline point on the way to a draw encoder.</summary>
    private struct Pen(PaintTransform transform, GpuDraw draw) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y)
        {
            TransformPoint(transform, ref x, ref y);
            draw.MoveTo(x, y);
        }

        public void LineTo(float x, float y)
        {
            TransformPoint(transform, ref x, ref y);
            draw.LineTo(x, y);
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
            TransformPoint(transform, ref cx, ref cy);
            TransformPoint(transform, ref x, ref y);
            draw.QuadraticTo(cx, cy, x, y);
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            TransformPoint(transform, ref c1x, ref c1y);
            TransformPoint(transform, ref c2x, ref c2y);
            TransformPoint(transform, ref x, ref y);
            draw.CubicTo(c1x, c1y, c2x, c2y, x, y);
        }

        public readonly void Close() => draw.Close();
    }

    /// <summary>
    /// Encodes <paramref name="clip"/>'s outline into a sub-blob (once; memoized on the slot) and
    /// accumulates its extents. Returns the sub-blob index, or -1 to skip the layer.
    /// </summary>
    private int EmitClipSubBlob(ref PendingClip clip)
    {
        if (clip.SubBlobIndex >= 0)
        {
            _extMinX = Math.Min(_extMinX, clip.ExtX0);
            _extMaxX = Math.Max(_extMaxX, clip.ExtX1);
            _extMinY = Math.Min(_extMinY, clip.ExtY0);
            _extMaxY = Math.Max(_extMaxY, clip.ExtY1);
            return clip.SubBlobIndex;
        }
        if (clip.SubBlobIndex == ClipEmpty)
        {
            return -1;
        }
        if (_subCount >= MaxSubBlobs)
        {
            _unsupported = true;
            return -1;
        }
        // Out of budget: skip the outline extraction entirely.
        if (_budgetRemaining < 0)
        {
            _unsupported = true;
            return -1;
        }
        _scratchDraw ??= new GpuDraw();
        GpuDraw scratch = _scratchDraw;
        scratch.Clear();
        scratch.SetBudget(_budgetRemaining);

        Font font = clip.Font!;
        bool ok;
        if (IsIdentity(clip.Transform))
        {
            ok = scratch.DrawGlyph(font, clip.Glyph);
        }
        else
        {
            // The transform current at push_clip_glyph time, not the innermost one.
            (int xs, int ys) = font.Scale;
            scratch.SetScale(xs, ys);
            var pen = new Pen(clip.Transform, scratch);
            ok = font.DrawGlyph(clip.Glyph, ref pen, ref scratch.BudgetRemainingRef);
            scratch.Close();
        }
        _budgetRemaining = scratch.BudgetRemaining;
        if (!ok)
        {
            return -1;  // The clip glyph has no outline.
        }

        GpuBlob? blob = scratch.Encode(out GlyphExtents ext);
        if (blob is not null && blob.Length == 0)
        {
            clip.SubBlobIndex = ClipEmpty;
            return -1;
        }
        if (blob is null || !PushSubBlob(blob.Data))
        {
            scratch.RecycleBlob(blob);
            _unsupported = true;
            return -1;
        }
        scratch.RecycleBlob(blob);

        int x0 = ext.XBearing;
        int x1 = SaturateAdd(ext.XBearing, ext.Width);
        int y0 = ext.YBearing;
        int y1 = SaturateAdd(ext.YBearing, ext.Height);
        _extMinX = Math.Min(_extMinX, Math.Min(x0, x1));
        _extMaxX = Math.Max(_extMaxX, Math.Max(x0, x1));
        _extMinY = Math.Min(_extMinY, Math.Min(y0, y1));
        _extMaxY = Math.Max(_extMaxY, Math.Max(y0, y1));

        int idx = _subCount - 1;
        clip.SubBlobIndex = idx;
        clip.ExtX0 = Math.Min(x0, x1);
        clip.ExtY0 = Math.Min(y0, y1);
        clip.ExtX1 = Math.Max(x0, x1);
        clip.ExtY1 = Math.Max(y0, y1);
        return idx;
    }

    private static bool IsIdentity(in PaintTransform t) =>
        t.XX == 1 && t.YX == 0 && t.XY == 0 && t.YY == 1 && t.X0 == 0 && t.Y0 == 0;

    /// <summary>
    /// Emits a sub-blob for every clip on the stack; false when a clip is empty, encoding failed or
    /// the budget is spent (the layer is skipped).
    /// </summary>
    private bool EmitAllClipSubBlobs(Span<int> output)
    {
        output.Fill(-1);
        int depth = Math.Min(_clipDepth, MaxClipDepth);
        for (int i = 0; i < depth; i++)
        {
            output[i] = EmitClipSubBlob(ref _clipStack[i]);
            if (output[i] < 0)
            {
                return false;
            }
            // The shader walks the clip's bands again for every layer under it: charge each
            // reference, in texels, so the layer count cannot multiply with the clip size.
            uint texels = (uint)(_subLengths[output[i]] / 8);
            if (!GpuBudget.Spend(ref _budgetRemaining, 1, texels))
            {
                _unsupported = true;
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// A layer with no glyph/path clip takes its shape from the innermost rectangle clip in effect,
    /// encoded as a path clip. True if one was pushed; the caller pops it.
    /// </summary>
    private bool PushRootRectClip()
    {
        int n = Math.Min(_rectClips[0], _rootRects.Length);
        if (n == 0)
        {
            return false;
        }
        RootRect rect = _rootRects[n - 1];
        IGlyphOutlineSink? df = PushClipPathStart();
        if (df is null)
        {
            return false;
        }
        _pendingClipPathTransform = rect.Transform;
        df.MoveTo(rect.XMin, rect.YMin);
        df.LineTo(rect.XMax, rect.YMin);
        df.LineTo(rect.XMax, rect.YMax);
        df.LineTo(rect.XMin, rect.YMax);
        df.Close();
        PushClipPathEnd();
        return _clipDepth != 0;
    }

    /// <summary>The checks every layer starts with; false to drop the layer.</summary>
    private bool BeginLayer(out bool rootRectClip)
    {
        rootRectClip = false;
        if (_unsupported)
        {
            return false;
        }
        if (_clipDepth == 0)
        {
            if (!PushRootRectClip())
            {
                return false;
            }
            rootRectClip = true;
        }
        if (_numOps >= MaxOps)
        {
            _unsupported = true;
            if (rootRectClip)
            {
                _clipDepth--;
                rootRectClip = false;
            }
            return false;
        }
        return true;
    }

    private void WriteLayerHeader(Span<short> o, short opType, short flags, ReadOnlySpan<int> clipIdx)
    {
        if (clipIdx[1] >= 0)
        {
            flags |= FlagHasClip2;
        }
        if (clipIdx[2] >= 0)
        {
            flags |= FlagHasClip3;
        }
        o[0] = opType;
        o[1] = flags;
        o[2] = unchecked((short)((clipIdx[0] >> 16) & 0xffff));
        o[3] = unchecked((short)(clipIdx[0] & 0xffff));
        o[4] = clipIdx[1] >= 0 ? unchecked((short)((clipIdx[1] >> 16) & 0xffff)) : (short)0;
        o[5] = clipIdx[1] >= 0 ? unchecked((short)(clipIdx[1] & 0xffff)) : (short)0;
        o[6] = clipIdx[2] >= 0 ? unchecked((short)((clipIdx[2] >> 16) & 0xffff)) : (short)0;
        o[7] = clipIdx[2] >= 0 ? unchecked((short)(clipIdx[2] & 0xffff)) : (short)0;
    }

    private void EmitSolid(bool isForeground, Color color)
    {
        if (!BeginLayer(out bool rootRectClip))
        {
            return;
        }
        try
        {
            Span<int> clipIdx = stackalloc int[MaxClipDepth];
            if (!EmitAllClipSubBlobs(clipIdx))
            {
                return;
            }
            // LAYER_SOLID, 3 texels: op, flags, clip1 (hi, lo) | clip2, clip3 | r, g, b, a (Q15).
            // Clip payloads hold sub-blob indices, patched into texel offsets by Encode.
            Span<short> o = GrowOps(12);
            WriteLayerHeader(o, OpLayerSolid, isForeground ? FlagIsForeground : (short)0, clipIdx);
            ColorToQ15Rgba(color, o[8..]);
            _numOps++;
        }
        finally
        {
            if (rootRectClip)
            {
                _clipDepth--;
            }
        }
    }

    private bool FetchColorStops(ColorLine colorLine)
    {
        int count = colorLine.Stops.Length;
        if (count == 0)
        {
            _stopsCount = 0;
            return false;
        }
        if (_stopsScratch.Length < count)
        {
            _stopsScratch = new ColorStop[Math.Max(count, _stopsScratch.Length * 2)];
        }
        colorLine.Stops.CopyTo(_stopsScratch);
        _stopsCount = count;
        return true;
    }

    /// <summary><c>hb_paint_normalize_color_line</c>: sorts the stops (stably) and rescales their offsets to [0, 1].</summary>
    internal static void NormalizeColorLine(Span<ColorStop> stops, out float min, out float max)
    {
        if (stops.Length == 0)
        {
            min = max = 0f;
            return;
        }
        // hb_color_stops_sort: a stable sort by offset.
        for (int i = 1; i < stops.Length; i++)
        {
            ColorStop s = stops[i];
            int j = i;
            while (j > 0 && s.Offset < stops[j - 1].Offset)
            {
                stops[j] = stops[j - 1];
                j--;
            }
            stops[j] = s;
        }
        float mn = stops[0].Offset, mx = stops[0].Offset;
        for (int i = 1; i < stops.Length; i++)
        {
            mn = HbMin(mn, stops[i].Offset);
            mx = HbMax(mx, stops[i].Offset);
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

    // hb_min / hb_max: a <= b ? a : b, b <= a ? a : b (NaN keeps the second).
    private static float HbMin(float a, float b) => a <= b ? a : b;

    private static float HbMax(float a, float b) => a >= b ? a : b;

    /// <summary><c>hb_paint_reduce_linear_anchors</c>: COLRv1's three anchors to a two-point axis.</summary>
    internal static void ReduceLinearAnchors(float x0, float y0, float x1, float y1, float x2, float y2,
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
        // P1 on the line through P0 and P2 has its foot at P0.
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

    /// <summary>Appends the stops to the gradient data: (offset Q15, is_foreground, 0, 0), (r, g, b, a Q15) each.</summary>
    private void AppendColorStops(ref int length, ReadOnlySpan<ColorStop> stops)
    {
        EnsureGrad(length + (stops.Length * 8));
        Span<short> p = _gradScratch.AsSpan(length, stops.Length * 8);
        for (int i = 0; i < stops.Length; i++)
        {
            float off = stops[i].Offset;
            if (off < -1f)
            {
                off = -1f;
            }
            else if (off > 1f)
            {
                off = 1f;
            }
            Span<short> q = p.Slice(i * 8, 8);
            q[0] = (short)(off * 32767f);
            q[1] = (short)(stops[i].IsForeground ? 1 : 0);
            q[2] = 0;
            q[3] = 0;
            ColorToQ15Rgba(stops[i].Color, q[4..]);
        }
        length += stops.Length * 8;
    }

    private void EnsureGrad(int length)
    {
        if (_gradScratch.Length < length)
        {
            Array.Resize(ref _gradScratch, Math.Max(length, _gradScratch.Length * 2));
        }
    }

    /// <summary>Stores the gradient data as a sub-blob and emits the LAYER_GRADIENT op referring to it.</summary>
    private void FinishGradient(int gradLength, int subtype, ReadOnlySpan<int> clipIdx, PaintExtend extend, int stopCount)
    {
        if (!PushSubBlob(MemoryMarshal.AsBytes(_gradScratch.AsSpan(0, gradLength))))
        {
            _unsupported = true;
            return;
        }
        int gradIdx = _subCount - 1;
        // LAYER_GRADIENT, 3 texels: op, flags (bits 0-7 subtype), clip1 | clip2, clip3 |
        // gradient (hi, lo), extend, stop count.
        Span<short> o = GrowOps(12);
        WriteLayerHeader(o, OpLayerGradient, (short)subtype, clipIdx);
        o[8] = unchecked((short)((gradIdx >> 16) & 0xffff));
        o[9] = unchecked((short)(gradIdx & 0xffff));
        o[10] = (short)extend;
        o[11] = (short)stopCount;
        _numOps++;
    }

    private void EmitLinear(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        if (!BeginLayer(out bool rootRectClip))
        {
            return;
        }
        try
        {
            if (!FetchColorStops(colorLine))
            {
                return;
            }
            Span<ColorStop> stops = _stopsScratch.AsSpan(0, _stopsCount);
            PaintExtend extend = colorLine.Extend;
            Span<int> clipIdx = stackalloc int[MaxClipDepth];
            if (!EmitAllClipSubBlobs(clipIdx))
            {
                return;
            }
            // texel 0: p0 (rendered), d = p1 - p0 (untransformed); texel 1: L^-1 Q10; then the stops.
            EnsureGrad(8);
            Span<short> g = _gradScratch;
            ReduceLinearAnchors(x0, y0, x1, y1, x2, y2, out float lx0, out float ly0, out float lx1, out float ly1);
            NormalizeColorLine(stops, out float mn, out float mx);
            float dx = lx1 - lx0, dy = ly1 - ly0;
            float ax0 = lx0 + (mn * dx), ay0 = ly0 + (mn * dy);
            float ax1 = lx0 + (mx * dx), ay1 = ly0 + (mx * dy);
            float p0x = ax0, p0y = ay0;
            TransformPoint(_curTransform, ref p0x, ref p0y);
            g[0] = ClampI16(p0x);
            g[1] = ClampI16(p0y);
            g[2] = ClampI16(ax1 - ax0);
            g[3] = ClampI16(ay1 - ay0);
            LinvQ10(_curTransform, g.Slice(4, 4));
            int length = 8;
            AppendColorStops(ref length, stops);
            FinishGradient(length, 0, clipIdx, extend, stops.Length);
        }
        finally
        {
            if (rootRectClip)
            {
                _clipDepth--;
            }
        }
    }

    private void EmitRadial(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        if (!BeginLayer(out bool rootRectClip))
        {
            return;
        }
        try
        {
            if (!FetchColorStops(colorLine))
            {
                return;
            }
            Span<ColorStop> stops = _stopsScratch.AsSpan(0, _stopsCount);
            PaintExtend extend = colorLine.Extend;
            Span<int> clipIdx = stackalloc int[MaxClipDepth];
            if (!EmitAllClipSubBlobs(clipIdx))
            {
                return;
            }
            // texel 0: c0 (rendered), d = c1 - c0; texel 1: r0, r1; texel 2: L^-1 Q10; then the stops.
            EnsureGrad(12);
            Span<short> g = _gradScratch;
            NormalizeColorLine(stops, out float mn, out float mx);
            float dx = x1 - x0, dy = y1 - y0, dr = r1 - r0;
            float cx0 = x0 + (mn * dx), cy0 = y0 + (mn * dy), cr0 = r0 + (mn * dr);
            float cx1 = x0 + (mx * dx), cy1 = y0 + (mx * dy), cr1 = r0 + (mx * dr);
            float cx0r = cx0, cy0r = cy0;
            TransformPoint(_curTransform, ref cx0r, ref cy0r);
            g[0] = ClampI16(cx0r);
            g[1] = ClampI16(cy0r);
            g[2] = ClampI16(cx1 - cx0);
            g[3] = ClampI16(cy1 - cy0);
            g[4] = ClampI16(cr0);
            g[5] = ClampI16(cr1);
            g[6] = 0;
            g[7] = 0;
            LinvQ10(_curTransform, g.Slice(8, 4));
            int length = 12;
            AppendColorStops(ref length, stops);
            FinishGradient(length, 1, clipIdx, extend, stops.Length);
        }
        finally
        {
            if (rootRectClip)
            {
                _clipDepth--;
            }
        }
    }

    private static short RadToQ14Pi(float rad)
    {
        float v = rad * (float)(1.0 / Math.PI);  // fraction of pi
        if (v <= -2f)
        {
            return -32768;
        }
        if (v >= 2f)
        {
            return 32767;
        }
        return (short)(v * 16384f);
    }

    private void EmitSweep(ColorLine colorLine, float cx, float cy, float startAngle, float endAngle)
    {
        if (!BeginLayer(out bool rootRectClip))
        {
            return;
        }
        try
        {
            if (!FetchColorStops(colorLine))
            {
                return;
            }
            Span<ColorStop> stops = _stopsScratch.AsSpan(0, _stopsCount);
            PaintExtend extend = colorLine.Extend;
            Span<int> clipIdx = stackalloc int[MaxClipDepth];
            if (!EmitAllClipSubBlobs(clipIdx))
            {
                return;
            }
            // texel 0: center (rendered), start and end angles (Q14 fractions of pi, untransformed);
            // texel 1: L^-1 Q10; then the stops.
            EnsureGrad(8);
            Span<short> g = _gradScratch;
            NormalizeColorLine(stops, out float mn, out float mx);
            float span = endAngle - startAngle;
            float aLo = startAngle + (mn * span);
            float aHi = startAngle + (mx * span);
            float tcx = cx, tcy = cy;
            TransformPoint(_curTransform, ref tcx, ref tcy);
            g[0] = ClampI16(tcx);
            g[1] = ClampI16(tcy);
            g[2] = RadToQ14Pi(aLo);
            g[3] = RadToQ14Pi(aHi);
            LinvQ10(_curTransform, g.Slice(4, 4));
            int length = 8;
            AppendColorStops(ref length, stops);
            FinishGradient(length, 2, clipIdx, extend, stops.Length);
        }
        finally
        {
            if (rootRectClip)
            {
                _clipDepth--;
            }
        }
    }

    // ---- Encode.

    /// <summary>
    /// Encodes the accumulated paint (<c>hb_gpu_paint_encode</c>) and clears the encoder (palette,
    /// custom colors, scale and budget setting are kept).
    /// </summary>
    /// <param name="extents">The extents of the layers in font units, y up (height negative); zero when empty or failed.</param>
    /// <returns>
    /// The blob; <see cref="GpuBlob.Empty"/> when nothing has ink; null when the paint used something the
    /// encoder does not support (images, groups or clips nested too deep, too many ops, the budget spent).
    /// </returns>
    public GpuBlob? Encode(out GlyphExtents extents)
    {
        try
        {
            return EncodeCore(out extents);
        }
        finally
        {
            Clear();
        }
    }

    /// <summary><see cref="Encode(out GlyphExtents)"/> without the extents.</summary>
    public GpuBlob? Encode() => Encode(out _);

    private GpuBlob? EncodeCore(out GlyphExtents extents)
    {
        extents = default;
        if (_unsupported)
        {
            return null;
        }
        // No ink, or only group ops left: the empty blob.
        if (_numOps == 0 || _extMinX > _extMaxX)
        {
            return GpuBlob.Empty;
        }
        const int HeaderTexels = 2;
        const int TexelBytes = 8;
        int opsTexels = _opsLength / 4;
        if (_subBytes % TexelBytes != 0)
        {
            return null;
        }
        long total = ((long)HeaderTexels * TexelBytes) + ((long)_opsLength * 2) + _subBytes;
        if (total > uint.MaxValue || total > Array.MaxLength)
        {
            return null;
        }
        int totalBytes = (int)total;
        byte[] raw = GpuBlob.Acquire(_recycled, totalBytes);
        Span<short> buf = MemoryMarshal.Cast<byte, short>(raw.AsSpan(0, totalBytes));

        // Texel offset of each sub-blob from the blob start.
        if (_subOffsetScratch.Length < _subCount)
        {
            _subOffsetScratch = new int[Math.Max(_subCount, _subOffsetScratch.Length * 2)];
        }
        Span<int> subOffsets = _subOffsetScratch.AsSpan(0, _subCount);
        int cursor = HeaderTexels + opsTexels;
        for (int i = 0; i < _subCount; i++)
        {
            subOffsets[i] = cursor;
            cursor += _subLengths[i] / TexelBytes;
        }

        // Header; the font scale sits where a draw blob has it, for the shader's hb_gpu_ppem().
        buf[0] = (short)Math.Clamp(_extMinX, -0x7fff, 0x7fff);
        buf[1] = (short)Math.Clamp(_extMinY, -0x7fff, 0x7fff);
        buf[2] = (short)Math.Clamp(_extMaxX, -0x7fff, 0x7fff);
        buf[3] = (short)Math.Clamp(_extMaxY, -0x7fff, 0x7fff);
        buf[4] = (short)_numOps;
        buf[5] = HeaderTexels;
        buf[6] = (short)Math.Clamp(_xScale, -32768, 32767);
        buf[7] = (short)Math.Clamp(_yScale, -32768, 32767);

        // Op stream: copy, then patch sub-blob indices into texel offsets.
        Span<short> ops = buf.Slice(HeaderTexels * 4, _opsLength);
        _ops.AsSpan(0, _opsLength).CopyTo(ops);
        Span<int> slots = stackalloc int[4];
        int k0 = 0;
        while (k0 < _opsLength)
        {
            short opType = ops[k0];
            switch (opType)
            {
                case OpLayerSolid:
                case OpLayerGradient:
                {
                    short flags = ops[k0 + 1];
                    slots[0] = 2;
                    slots[1] = (flags & FlagHasClip2) != 0 ? 4 : 0;
                    slots[2] = (flags & FlagHasClip3) != 0 ? 6 : 0;
                    slots[3] = opType == OpLayerGradient ? 8 : 0;
                    for (int k = 0; k < 4; k++)
                    {
                        if (slots[k] == 0)
                        {
                            continue;
                        }
                        int p = k0 + slots[k];
                        uint idx = ((uint)(ushort)ops[p] << 16) | (ushort)ops[p + 1];
                        if (idx < (uint)_subCount)
                        {
                            int off = subOffsets[(int)idx];
                            ops[p] = unchecked((short)((off >> 16) & 0xffff));
                            ops[p + 1] = unchecked((short)(off & 0xffff));
                        }
                    }
                    k0 += 12;
                    break;
                }
                case OpPushGroup:
                case OpPopGroup:
                    k0 += 4;
                    break;
                default:
                    return null;
            }
        }

        // Sub-payloads in recorded order.
        _subData.AsSpan(0, _subBytes).CopyTo(raw.AsSpan((HeaderTexels * TexelBytes) + (_opsLength * 2)));

        extents = new GlyphExtents(_extMinX, _extMaxY, SaturateSub(_extMaxX, _extMinX), SaturateSub(_extMinY, _extMaxY));

        GpuBlob? recycled = _recycled;
        _recycled = null;
        return GpuBlob.Finalize(raw, totalBytes, recycled);
    }

    // ---- Lifecycle.

    /// <summary>
    /// Discards the accumulated paint (<c>hb_gpu_paint_clear</c>); palette, custom colors, scale and the
    /// budget setting are kept.
    /// </summary>
    public void Clear()
    {
        _opsLength = 0;
        _numOps = 0;
        _subCount = 0;
        _subBytes = 0;
        _clipDepth = 0;
        _groupDepth = 0;
        Array.Clear(_rectClips);
        Array.Clear(_clipStack);
        _pendingClipPath = false;
        _unsupported = false;
        RechargeBudget();
        _curTransform = PaintTransform.Identity;
        _transformDepth = 0;
        _extMinX = 0x7fffffff;
        _extMinY = 0x7fffffff;
        _extMaxX = -0x7fffffff;
        _extMaxY = -0x7fffffff;
    }

    /// <summary>Clears the encoder and resets palette, custom colors, scale and budget (<c>hb_gpu_paint_reset</c>).</summary>
    public void Reset()
    {
        _xScale = 0;
        _yScale = 0;
        _palette = 0;
        _budget = GpuBudget.Default;
        _customPalette = null;
        Clear();
    }

    /// <summary>Hands back a blob this encoder returned (<c>hb_gpu_paint_recycle_blob</c>) for its memory to be reused.</summary>
    public void RecycleBlob(GpuBlob? blob) => _recycled = GpuBlob.Stash(blob);
}
