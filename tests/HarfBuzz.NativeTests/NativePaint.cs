// Native hb_font_paint_glyph and hb_ot_color_* through P/Invoke, recorded as text traces that
// the managed IPaintFuncs recorder produces too.
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HarfBuzz.NativeTests;

/// <summary>
/// Records paint calls as lines of text with values rounded to 1/100. Identity transforms are
/// left out (with their pops), so traces do not depend on how many no-op transforms an engine pushes.
/// </summary>
public sealed class PaintTrace
{
    private readonly Stack<bool> _transforms = new();

    public List<string> Lines { get; } = [];

    private static string F(float v) => MathF.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture) is "-0" ? "0" : MathF.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static string C(uint color) => color.ToString("X8", CultureInfo.InvariantCulture);

    public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        bool identity = xx == 1 && yx == 0 && xy == 0 && yy == 1 && dx == 0 && dy == 0;
        _transforms.Push(!identity);
        if (!identity)
        {
            Lines.Add($"push_transform {F(xx)} {F(yx)} {F(xy)} {F(yy)} {F(dx)} {F(dy)}");
        }
    }

    public void PopTransform()
    {
        if (!_transforms.TryPop(out bool recorded) || recorded)
        {
            Lines.Add("pop_transform");
        }
    }

    public void PushClipGlyph(uint glyph) => Lines.Add($"push_clip_glyph {glyph}");

    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => Lines.Add($"push_clip_rectangle {F(xMin)} {F(yMin)} {F(xMax)} {F(yMax)}");

    public void PopClip() => Lines.Add("pop_clip");

    public void Color(bool isForeground, uint color) => Lines.Add($"color {(isForeground ? "fg " : "")}{C(color)}");

    public void Image(int length, int hash, uint width, uint height, uint format, float slant, GlyphExtents? extents) =>
        Lines.Add($"image {length}:{hash:X8} {width}x{height} {new Tag(format)} {F(slant)} {extents}");

    private static string Stops(PaintExtend extend, ReadOnlySpan<ColorStop> stops)
    {
        var parts = new List<string> { extend.ToString() };
        foreach (ColorStop s in stops)
        {
            parts.Add($"{F(s.Offset)}:{(s.IsForeground ? "fg" : "")}{C(s.Color.Value)}");
        }
        return string.Join(' ', parts);
    }

    public void Linear(PaintExtend extend, ReadOnlySpan<ColorStop> stops, float x0, float y0, float x1, float y1, float x2, float y2) =>
        Lines.Add($"linear_gradient {F(x0)} {F(y0)} {F(x1)} {F(y1)} {F(x2)} {F(y2)} [{Stops(extend, stops)}]");

    public void Radial(PaintExtend extend, ReadOnlySpan<ColorStop> stops, float x0, float y0, float r0, float x1, float y1, float r1) =>
        Lines.Add($"radial_gradient {F(x0)} {F(y0)} {F(r0)} {F(x1)} {F(y1)} {F(r1)} [{Stops(extend, stops)}]");

    public void Sweep(PaintExtend extend, ReadOnlySpan<ColorStop> stops, float x0, float y0, float a0, float a1) =>
        Lines.Add($"sweep_gradient {F(x0)} {F(y0)} {F(a0)} {F(a1)} [{Stops(extend, stops)}]");

    public void PushGroup() => Lines.Add("push_group");

    public void PushGroupFor(uint mode) => Lines.Add($"push_group_for {(CompositeMode)mode}");

    public void FillGlyph(uint glyph, bool isForeground, uint color) => Lines.Add($"fill_glyph {glyph} {(isForeground ? "fg " : "")}{C(color)}");

    public void PopGroup(uint mode) => Lines.Add($"pop_group {(CompositeMode)mode}");

    public static int Hash(ReadOnlySpan<byte> data)
    {
        int h = 17;
        foreach (byte b in data)
        {
            h = unchecked((h * 31) + b);
        }
        return h;
    }
}

/// <summary>The managed side of <see cref="PaintTrace"/>.</summary>
public struct ManagedPaintRecorder(PaintTrace trace) : IPaintFuncs
{
    public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) => trace.PushTransform(xx, yx, xy, yy, dx, dy);

    public readonly void PopTransform() => trace.PopTransform();

    public readonly bool ColorGlyph(uint glyph, Font font) => false;

    public readonly void PushClipGlyph(uint glyph, Font font) => trace.PushClipGlyph(glyph);

    public readonly void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => trace.PushClipRectangle(xMin, yMin, xMax, yMax);

    public readonly void PopClip() => trace.PopClip();

    public readonly void Color(bool isForeground, Color color) => trace.Color(isForeground, color.Value);

    public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
    {
        trace.Image(data.Length, PaintTrace.Hash(data), width, height, format.Value, slant, extents);
        return true;
    }

    public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) =>
        trace.Linear(colorLine.Extend, colorLine.Stops, x0, y0, x1, y1, x2, y2);

    public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) =>
        trace.Radial(colorLine.Extend, colorLine.Stops, x0, y0, r0, x1, y1, r1);

    public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) =>
        trace.Sweep(colorLine.Extend, colorLine.Stops, x0, y0, startAngle, endAngle);

    public readonly void PushGroup() => trace.PushGroup();

    public readonly void PopGroup(CompositeMode mode) => trace.PopGroup((uint)mode);

    public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
    {
        color = default;
        return false;
    }
}

/// <summary>
/// <see cref="ManagedPaintRecorder"/> that also implements <c>fill_glyph</c> and <c>push_group_for</c>, against
/// native paint funcs that set them too.
/// </summary>
public struct ManagedFullPaintRecorder(PaintTrace trace) : IPaintFuncs
{
    private ManagedPaintRecorder _inner = new(trace);

    public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) => _inner.PushTransform(xx, yx, xy, yy, dx, dy);

    public readonly void PopTransform() => _inner.PopTransform();

    public readonly bool ColorGlyph(uint glyph, Font font) => false;

    public readonly void PushClipGlyph(uint glyph, Font font) => _inner.PushClipGlyph(glyph, font);

    public readonly void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => _inner.PushClipRectangle(xMin, yMin, xMax, yMax);

    public readonly void PopClip() => _inner.PopClip();

    public readonly void Color(bool isForeground, Color color) => _inner.Color(isForeground, color);

    public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) =>
        _inner.Image(data, width, height, format, slant, extents);

    public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) =>
        _inner.LinearGradient(colorLine, x0, y0, x1, y1, x2, y2);

    public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) =>
        _inner.RadialGradient(colorLine, x0, y0, r0, x1, y1, r1);

    public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) =>
        _inner.SweepGradient(colorLine, x0, y0, startAngle, endAngle);

    public readonly void PushGroup() => _inner.PushGroup();

    public readonly void PopGroup(CompositeMode mode) => _inner.PopGroup(mode);

    public readonly bool CustomPaletteColor(uint colorIndex, out Color color) => _inner.CustomPaletteColor(colorIndex, out color);

    public readonly void FillGlyph(uint glyph, Font font, bool isForeground, Color color) => trace.FillGlyph(glyph, isForeground, color.Value);

    public readonly void PushGroupFor(CompositeMode mode) => trace.PushGroupFor((uint)mode);
}

public sealed unsafe partial class NativeFont
{
    public void SetNamedInstance(uint instance) => PaintNative.hb_font_set_var_named_instance(_font.Handle, instance);

    public void SetPpem(uint x, uint y) => PaintNative.hb_font_set_ppem(_font.Handle, x, y);

    /// <summary><c>hb_font_set_synthetic_slant</c> and <c>hb_font_set_synthetic_bold</c>.</summary>
    public void SetSynthetic(float slant, float xEmbolden, float yEmbolden, bool inPlace)
    {
        PaintNative.hb_font_set_synthetic_slant(_font.Handle, slant);
        PaintNative.hb_font_set_synthetic_bold(_font.Handle, xEmbolden, yEmbolden, inPlace ? 1 : 0);
    }

    /// <summary>Sets variations such as <c>wght=700</c> as <c>(tag, value)</c> pairs.</summary>
    public void SetVariations(ReadOnlySpan<(uint Tag, float Value)> variations)
    {
        fixed ((uint, float)* p = variations)
        {
            // SAFETY: hb_variation_t is a uint32 tag and a float; the span is pinned for the call.
            PaintNative.hb_font_set_variations(_font.Handle, p, (uint)variations.Length);
        }
    }

    public List<string> Paint(uint glyph, uint palette, uint foreground, bool full = false)
    {
        var trace = new PaintTrace();
        GCHandle handle = GCHandle.Alloc(trace);
        try
        {
            // SAFETY: the paint funcs are immutable statics; the handle outlives the synchronous paint call.
            PaintNative.hb_font_paint_glyph(_font.Handle, glyph, full ? PaintFuncs.FullInstance : PaintFuncs.Instance, GCHandle.ToIntPtr(handle), palette, foreground);
        }
        finally
        {
            handle.Free();
        }
        return trace.Lines;
    }

    public uint[] PaletteColors(uint palette)
    {
        uint count = PaintNative.hb_ot_color_palette_get_colors(_face.Handle, palette, 0, null, null);
        var colors = new uint[count];
        fixed (uint* p = colors)
        {
            // SAFETY: the array has room for count colors.
            PaintNative.hb_ot_color_palette_get_colors(_face.Handle, palette, 0, &count, p);
        }
        return colors;
    }

    public uint PaletteCount => PaintNative.hb_ot_color_palette_get_count(_face.Handle);

    public (uint Glyph, uint Color)[] Layers(uint glyph)
    {
        uint count = PaintNative.hb_ot_color_glyph_get_layers(_face.Handle, glyph, 0, null, null);
        var layers = new (uint, uint)[count];
        fixed ((uint, uint)* p = layers)
        {
            // SAFETY: hb_ot_color_layer_t is two uint32 fields; the array has room for count layers.
            PaintNative.hb_ot_color_glyph_get_layers(_face.Handle, glyph, 0, &count, p);
        }
        return layers;
    }

    public bool GlyphHasPaint(uint glyph) => PaintNative.hb_ot_color_glyph_has_paint(_face.Handle, glyph) != 0;

    public byte[] ReferencePng(uint glyph)
    {
        nint blob = PaintNative.hb_ot_color_glyph_reference_png(_font.Handle, glyph);
        try
        {
            uint length;
            byte* data = PaintNative.hb_blob_get_data(blob, &length);
            // SAFETY: the blob owns length readable bytes until destroyed below.
            return data is null ? [] : new ReadOnlySpan<byte>(data, (int)length).ToArray();
        }
        finally
        {
            PaintNative.hb_blob_destroy(blob);
        }
    }

    private static class PaintFuncs
    {
        public static readonly nint Instance = Create(false);

        /// <summary>With fill_glyph and push_group_for set too.</summary>
        public static readonly nint FullInstance = Create(true);

        private static nint Create(bool full)
        {
            nint f = PaintNative.hb_paint_funcs_create();
            PaintNative.hb_paint_funcs_set_push_transform_func(f, &PushTransform, 0, 0);
            PaintNative.hb_paint_funcs_set_pop_transform_func(f, &PopTransform, 0, 0);
            PaintNative.hb_paint_funcs_set_push_clip_glyph_func(f, &PushClipGlyph, 0, 0);
            PaintNative.hb_paint_funcs_set_push_clip_rectangle_func(f, &PushClipRectangle, 0, 0);
            PaintNative.hb_paint_funcs_set_pop_clip_func(f, &PopClip, 0, 0);
            PaintNative.hb_paint_funcs_set_color_func(f, &PaintColor, 0, 0);
            PaintNative.hb_paint_funcs_set_image_func(f, &Image, 0, 0);
            PaintNative.hb_paint_funcs_set_linear_gradient_func(f, &Linear, 0, 0);
            PaintNative.hb_paint_funcs_set_radial_gradient_func(f, &Radial, 0, 0);
            PaintNative.hb_paint_funcs_set_sweep_gradient_func(f, &Sweep, 0, 0);
            PaintNative.hb_paint_funcs_set_push_group_func(f, &PushGroup, 0, 0);
            PaintNative.hb_paint_funcs_set_pop_group_func(f, &PopGroup, 0, 0);
            if (full)
            {
                PaintNative.hb_paint_funcs_set_push_group_for_func(f, &PushGroupFor, 0, 0);
                PaintNative.hb_paint_funcs_set_fill_glyph_func(f, &FillGlyph, 0, 0);
            }
            PaintNative.hb_paint_funcs_make_immutable(f);
            return f;
        }

        private static PaintTrace T(nint data) => (PaintTrace)GCHandle.FromIntPtr(data).Target!;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeColorStop
        {
            public float Offset;
            public int IsForeground;
            public uint Color;
        }

        private static (PaintExtend, ColorStop[]) Stops(nint colorLine)
        {
            uint total = PaintNative.hb_color_line_get_color_stops(colorLine, 0, null, null);
            var stops = new NativeColorStop[total];
            uint count = total;
            fixed (NativeColorStop* p = stops)
            {
                // SAFETY: room for total stops.
                PaintNative.hb_color_line_get_color_stops(colorLine, 0, &count, p);
            }
            return ((PaintExtend)PaintNative.hb_color_line_get_extend(colorLine),
                [.. stops.Take((int)count).Select(s => new ColorStop(s.Offset, s.IsForeground != 0, new Color(s.Color)))]);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PushTransform(nint funcs, nint data, float xx, float yx, float xy, float yy, float dx, float dy, nint user) =>
            T(data).PushTransform(xx, yx, xy, yy, dx, dy);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PopTransform(nint funcs, nint data, nint user) => T(data).PopTransform();

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PushClipGlyph(nint funcs, nint data, uint glyph, nint font, nint user) => T(data).PushClipGlyph(glyph);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PushClipRectangle(nint funcs, nint data, float xMin, float yMin, float xMax, float yMax, nint user) =>
            T(data).PushClipRectangle(xMin, yMin, xMax, yMax);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PopClip(nint funcs, nint data, nint user) => T(data).PopClip();

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PaintColor(nint funcs, nint data, int isForeground, uint color, nint user) => T(data).Color(isForeground != 0, color);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int Image(nint funcs, nint data, nint blob, uint width, uint height, uint format, float slant, GlyphExtents* extents, nint user)
        {
            uint length;
            byte* bytes = PaintNative.hb_blob_get_data(blob, &length);
            // SAFETY: the blob is alive for the callback; extents is null or points at an hb_glyph_extents_t.
            var span = bytes is null ? default : new ReadOnlySpan<byte>(bytes, (int)length);
            T(data).Image(span.Length, PaintTrace.Hash(span), width, height, format, slant, extents is null ? null : *extents);
            return 1;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Linear(nint funcs, nint data, nint colorLine, float x0, float y0, float x1, float y1, float x2, float y2, nint user)
        {
            (PaintExtend e, ColorStop[] s) = Stops(colorLine);
            T(data).Linear(e, s, x0, y0, x1, y1, x2, y2);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Radial(nint funcs, nint data, nint colorLine, float x0, float y0, float r0, float x1, float y1, float r1, nint user)
        {
            (PaintExtend e, ColorStop[] s) = Stops(colorLine);
            T(data).Radial(e, s, x0, y0, r0, x1, y1, r1);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Sweep(nint funcs, nint data, nint colorLine, float x0, float y0, float a0, float a1, nint user)
        {
            (PaintExtend e, ColorStop[] s) = Stops(colorLine);
            T(data).Sweep(e, s, x0, y0, a0, a1);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PushGroup(nint funcs, nint data, nint user) => T(data).PushGroup();

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PopGroup(nint funcs, nint data, uint mode, nint user) => T(data).PopGroup(mode);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void PushGroupFor(nint funcs, nint data, uint mode, nint user) => T(data).PushGroupFor(mode);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void FillGlyph(nint funcs, nint data, uint glyph, nint font, int isForeground, uint color, nint user) =>
            T(data).FillGlyph(glyph, isForeground != 0, color);
    }
}

internal static unsafe partial class PaintNative
{
    private const string Lib = "libHarfBuzzSharp";

    [LibraryImport(Lib)]
    public static partial nint hb_paint_funcs_create();

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_make_immutable(nint funcs);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_push_transform_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, float, float, float, float, float, float, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_pop_transform_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_push_clip_glyph_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, uint, nint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_push_clip_rectangle_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, float, float, float, float, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_pop_clip_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_color_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, int, uint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_image_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, uint, uint, uint, float, GlyphExtents*, nint, int> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_linear_gradient_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, float, float, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_radial_gradient_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, float, float, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_sweep_gradient_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_push_group_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_pop_group_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_push_group_for_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial void hb_paint_funcs_set_fill_glyph_func(nint f, delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, uint, nint, void> fn, nint u, nint d);

    [LibraryImport(Lib)]
    public static partial uint hb_color_line_get_color_stops(nint colorLine, uint start, uint* count, void* stops);

    [LibraryImport(Lib)]
    public static partial int hb_color_line_get_extend(nint colorLine);

    [LibraryImport(Lib)]
    public static partial void hb_font_paint_glyph(nint font, uint glyph, nint funcs, nint data, uint palette, uint foreground);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_var_named_instance(nint font, uint instance);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_ppem(nint font, uint x, uint y);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_synthetic_slant(nint font, float slant);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_synthetic_bold(nint font, float xEmbolden, float yEmbolden, int inPlace);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_variations(nint font, void* variations, uint count);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_count(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_colors(nint face, uint palette, uint start, uint* count, uint* colors);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_glyph_get_layers(nint face, uint glyph, uint start, uint* count, void* layers);

    [LibraryImport(Lib)]
    public static partial int hb_ot_color_glyph_has_paint(nint face, uint glyph);

    [LibraryImport(Lib)]
    public static partial nint hb_ot_color_glyph_reference_png(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial byte* hb_blob_get_data(nint blob, uint* length);

    [LibraryImport(Lib)]
    public static partial void hb_blob_destroy(nint blob);
}
