// Raw hb_* bindings for the font digests of the sanitizer fuzz. They bind to the library name
// "hb-oracle", which resolves to HarfBuzzSharp's native HarfBuzz, or to the library named by
// HB_ORACLE_LIB (for example a build of .references/harfbuzz) to triage against another version.
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HarfBuzz.NativeTests;

internal static unsafe partial class OracleNative
{
    private const string Lib = "hb-oracle";

    /// <summary>The library named by HB_ORACLE_LIB, or null for HarfBuzzSharp's own.</summary>
    public static string? OracleLibrary => Environment.GetEnvironmentVariable("HB_ORACLE_LIB") is { Length: > 0 } oracle ? oracle : null;

    // With HB_ORACLE_LIB set, HarfBuzzSharp itself and the "libHarfBuzzSharp" imports of this assembly bind to the
    // oracle too, so every differential suite compares with that build (for example 15.2 from .references).
    [ModuleInitializer]
    internal static void RegisterResolver()
    {
        NativeLibrary.SetDllImportResolver(typeof(OracleNative).Assembly, static (name, assembly, path) =>
        {
            if (name != Lib && !(name == "libHarfBuzzSharp" && OracleLibrary is not null))
            {
                return 0;
            }
            return OracleLibrary is { } oracle ? NativeLibrary.Load(oracle) : NativeLibrary.Load("libHarfBuzzSharp", assembly, path);
        });
        if (OracleLibrary is not null)
        {
            NativeLibrary.SetDllImportResolver(typeof(HarfBuzzSharp.Blob).Assembly, static (name, _, _) =>
                name.Contains("HarfBuzzSharp", StringComparison.Ordinal) && OracleLibrary is { } oracle ? NativeLibrary.Load(oracle) : 0);
        }
    }

    public static string Version => Marshal.PtrToStringUTF8(hb_version_string()) ?? "?";

    [LibraryImport(Lib)]
    public static partial nint hb_version_string();

    [LibraryImport(Lib)]
    public static partial nint hb_blob_create(byte* data, uint length, int mode, nint user, nint destroy);

    [LibraryImport(Lib)]
    public static partial void hb_blob_destroy(nint blob);

    [LibraryImport(Lib)]
    public static partial byte* hb_blob_get_data(nint blob, uint* length);

    [LibraryImport(Lib)]
    public static partial uint hb_face_count(nint blob);

    [LibraryImport(Lib)]
    public static partial nint hb_face_create(nint blob, uint index);

    [LibraryImport(Lib)]
    public static partial void hb_face_destroy(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_face_get_upem(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_face_get_glyph_count(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_face_get_table_tags(nint face, uint start, uint* count, uint* tags);

    [LibraryImport(Lib)]
    public static partial nint hb_face_reference_table(nint face, uint tag);

    [LibraryImport(Lib)]
    public static partial nint hb_font_create(nint face);

    [LibraryImport(Lib)]
    public static partial void hb_font_destroy(nint font);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_var_named_instance(nint font, uint instance);

    [LibraryImport(Lib)]
    public static partial void hb_font_set_var_coords_normalized(nint font, int* coords, uint length);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_h_extents(nint font, FontExtentsNative* extents);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_v_extents(nint font, FontExtentsNative* extents);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_v_origin(nint font, uint glyph, int* x, int* y);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_name(nint font, uint glyph, byte* name, uint size);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_from_name(nint font, byte* name, int length, uint* glyph);

    /// <summary><c>hb_font_extents_t</c>: ascender, descender, line gap and nine reserved fields.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FontExtentsNative
    {
        public int Ascender, Descender, LineGap;
        private readonly int _r9, _r8, _r7, _r6, _r5, _r4, _r3, _r2, _r1;
    }

    [LibraryImport(Lib)]
    public static partial int hb_font_get_nominal_glyph(nint font, uint unicode, uint* glyph);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_variation_glyph(nint font, uint unicode, uint selector, uint* glyph);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_h_advance(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_v_advance(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial int hb_font_get_glyph_extents(nint font, uint glyph, GlyphExtents* extents);

    [LibraryImport(Lib)]
    public static partial void hb_font_draw_glyph(nint font, uint glyph, nint funcs, nint data);

    [LibraryImport(Lib)]
    public static partial void hb_font_paint_glyph(nint font, uint glyph, nint funcs, nint data, uint palette, uint foreground);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_get_axis_count(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_get_axis_infos(nint face, uint start, uint* count, AxisInfo* axes);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_get_named_instance_count(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_named_instance_get_design_coords(nint face, uint instance, uint* count, float* coords);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_count(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_colors(nint face, uint palette, uint start, uint* count, uint* colors);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_flags(nint face, uint palette);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_get_name_id(nint face, uint palette);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_palette_color_get_name_id(nint face, uint color);

    [LibraryImport(Lib)]
    public static partial int hb_ot_color_has_layers(nint face);

    [LibraryImport(Lib)]
    public static partial int hb_ot_color_has_paint(nint face);

    [LibraryImport(Lib)]
    public static partial int hb_ot_color_has_png(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_color_glyph_get_layers(nint face, uint glyph, uint start, uint* count, (uint Glyph, uint Color)* layers);

    [LibraryImport(Lib)]
    public static partial int hb_ot_color_glyph_has_paint(nint face, uint glyph);

    [LibraryImport(Lib)]
    public static partial nint hb_ot_color_glyph_reference_png(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial nint hb_draw_funcs_create();

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_make_immutable(nint funcs);

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_set_move_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, nint, void> func, nint user, nint destroy);

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_set_line_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, nint, void> func, nint user, nint destroy);

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_set_quadratic_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, nint, void> func, nint user, nint destroy);

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_set_cubic_to_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, float, float, float, float, float, float, nint, void> func, nint user, nint destroy);

    [LibraryImport(Lib)]
    public static partial void hb_draw_funcs_set_close_path_func(nint funcs, delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> func, nint user, nint destroy);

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
    public static partial uint hb_color_line_get_color_stops(nint colorLine, uint start, uint* count, void* stops);

    [LibraryImport(Lib)]
    public static partial int hb_color_line_get_extend(nint colorLine);

    [LibraryImport(Lib)]
    public static partial nint hb_buffer_create();

    [LibraryImport(Lib)]
    public static partial void hb_buffer_destroy(nint buffer);

    [LibraryImport(Lib)]
    public static partial int hb_aat_layout_has_substitution(nint face);

    [LibraryImport(Lib)]
    public static partial int hb_aat_layout_has_positioning(nint face);

    [LibraryImport(Lib)]
    public static partial int hb_aat_layout_has_tracking(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_aat_layout_get_feature_types(nint face, uint start, uint* count, uint* features);

    [LibraryImport(Lib)]
    public static partial uint hb_aat_layout_feature_type_get_name_id(nint face, uint type);

    [LibraryImport(Lib)]
    public static partial uint hb_aat_layout_feature_type_get_selector_infos(nint face, uint type, uint start, uint* count, AatSelectorInfo* selectors, uint* defaultIndex);

    /// <summary><c>hb_aat_layout_feature_selector_info_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AatSelectorInfo
    {
        public uint NameId;
        public uint Enable;
        public uint Disable;
        public uint Reserved;
    }

    [LibraryImport(Lib)]
    public static partial void hb_buffer_add_codepoints(nint buffer, uint* text, int length, uint offset, int itemLength);

    [LibraryImport(Lib)]
    public static partial void hb_buffer_set_direction(nint buffer, int direction);

    [LibraryImport(Lib)]
    public static partial void hb_buffer_set_flags(nint buffer, uint flags);

    [LibraryImport(Lib)]
    public static partial void hb_buffer_guess_segment_properties(nint buffer);

    [LibraryImport(Lib)]
    public static partial NativeGlyphInfo* hb_buffer_get_glyph_infos(nint buffer, uint* length);

    [LibraryImport(Lib)]
    public static partial NativeGlyphPosition* hb_buffer_get_glyph_positions(nint buffer, uint* length);

    /// <summary><c>hb_glyph_info_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeGlyphInfo
    {
        public uint Codepoint;
        public uint Mask;
        public uint Cluster;
        public uint Var1;
        public uint Var2;
    }

    /// <summary><c>hb_glyph_position_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeGlyphPosition
    {
        public int XAdvance;
        public int YAdvance;
        public int XOffset;
        public int YOffset;
        public uint Var;
    }

    [LibraryImport(Lib)]
    public static partial int hb_feature_from_string(byte* str, int length, NativeFeature* feature);

    [LibraryImport(Lib)]
    public static partial void hb_shape(nint font, nint buffer, NativeFeature* features, uint count);

    /// <summary><c>hb_feature_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeFeature
    {
        public uint Tag;
        public uint Value;
        public uint Start;
        public uint End;
    }

    /// <summary>Shapes <paramref name="codepoints"/> with <c>hb_shape</c> into hb-shape-like text.</summary>
    public static string Shape(byte[] data, uint[] codepoints, Direction direction, string[] features)
    {
        nint blob;
        fixed (byte* p = data)
        {
            // SAFETY: mode 0 (HB_MEMORY_MODE_DUPLICATE) copies the bytes before the call returns.
            blob = hb_blob_create(p, (uint)data.Length, 0, 0, 0);
        }
        nint face = hb_face_create(blob, 0);
        nint font = hb_font_create(face);
        nint buffer = hb_buffer_create();
        try
        {
            fixed (uint* c = codepoints)
            {
                // SAFETY: the array is pinned for the call.
                hb_buffer_add_codepoints(buffer, c, codepoints.Length, 0, codepoints.Length);
            }
            hb_buffer_set_direction(buffer, direction switch
            {
                Direction.LeftToRight => 4,
                Direction.RightToLeft => 5,
                Direction.TopToBottom => 6,
                Direction.BottomToTop => 7,
                Direction.Invalid => 0,
            });
            hb_buffer_set_flags(buffer, (uint)ManagedFont.ShapeFlags);
            hb_buffer_guess_segment_properties(buffer);
            var parsed = new NativeFeature[features.Length];
            for (int i = 0; i < features.Length; i++)
            {
                byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(features[i]);
                fixed (byte* u = utf8)
                fixed (NativeFeature* f = &parsed[i])
                {
                    // SAFETY: both are pinned for the call.
                    hb_feature_from_string(u, utf8.Length, f);
                }
            }
            fixed (NativeFeature* f = parsed)
            {
                // SAFETY: the features are pinned for the call.
                hb_shape(font, buffer, f, (uint)parsed.Length);
            }
            uint n;
            var info = hb_buffer_get_glyph_infos(buffer, &n);
            var pos = hb_buffer_get_glyph_positions(buffer, &n);
            var parts = new List<string>();
            for (int i = 0; i < n; i++)
            {
                // SAFETY: HarfBuzz returns n infos and n positions.
                parts.Add(Format(info[i].Codepoint, info[i].Cluster, pos[i].XAdvance, pos[i].YAdvance, pos[i].XOffset, pos[i].YOffset, info[i].Mask & (uint)GlyphFlags.Defined));
            }
            return "[" + string.Join('|', parts) + "]";
        }
        finally
        {
            hb_buffer_destroy(buffer);
            hb_font_destroy(font);
            hb_face_destroy(face);
            hb_blob_destroy(blob);
        }
    }

    public static string Format(uint glyph, uint cluster, int xAdvance, int yAdvance, int xOffset, int yOffset, uint flags) =>
        $"{glyph}={cluster}@{xOffset},{yOffset}+{xAdvance},{yAdvance}#{flags:X}";

    /// <summary><c>hb_ot_var_axis_info_t</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AxisInfo
    {
        public uint AxisIndex;
        public uint Tag;
        public uint NameId;
        public uint Flags;
        public float Min;
        public float Default;
        public float Max;
        public uint Reserved;
    }

    public static readonly nint DrawFuncs = CreateDrawFuncs();

    public static readonly nint PaintFuncs = CreatePaintFuncs();

    private static nint CreateDrawFuncs()
    {
        nint f = hb_draw_funcs_create();
        hb_draw_funcs_set_move_to_func(f, &MoveTo, 0, 0);
        hb_draw_funcs_set_line_to_func(f, &LineTo, 0, 0);
        hb_draw_funcs_set_quadratic_to_func(f, &QuadTo, 0, 0);
        hb_draw_funcs_set_cubic_to_func(f, &CubicTo, 0, 0);
        hb_draw_funcs_set_close_path_func(f, &Close, 0, 0);
        hb_draw_funcs_make_immutable(f);
        return f;
    }

    private static List<PathOp> Ops(nint data) => (List<PathOp>)GCHandle.FromIntPtr(data).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MoveTo(nint funcs, nint data, nint state, float x, float y, nint user) => Ops(data).Add(new PathOp('M', x, y));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LineTo(nint funcs, nint data, nint state, float x, float y, nint user) => Ops(data).Add(new PathOp('L', x, y));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void QuadTo(nint funcs, nint data, nint state, float cx, float cy, float x, float y, nint user) =>
        Ops(data).Add(new PathOp('Q', x, y, cx, cy));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CubicTo(nint funcs, nint data, nint state, float c1x, float c1y, float c2x, float c2y, float x, float y, nint user) =>
        Ops(data).Add(new PathOp('C', x, y, c1x, c1y, c2x, c2y));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Close(nint funcs, nint data, nint state, nint user) => Ops(data).Add(new PathOp('Z', 0, 0));

    private static nint CreatePaintFuncs()
    {
        nint f = hb_paint_funcs_create();
        hb_paint_funcs_set_push_transform_func(f, &PushTransform, 0, 0);
        hb_paint_funcs_set_pop_transform_func(f, &PopTransform, 0, 0);
        hb_paint_funcs_set_push_clip_glyph_func(f, &PushClipGlyph, 0, 0);
        hb_paint_funcs_set_push_clip_rectangle_func(f, &PushClipRectangle, 0, 0);
        hb_paint_funcs_set_pop_clip_func(f, &PopClip, 0, 0);
        hb_paint_funcs_set_color_func(f, &PaintColor, 0, 0);
        hb_paint_funcs_set_image_func(f, &Image, 0, 0);
        hb_paint_funcs_set_linear_gradient_func(f, &Linear, 0, 0);
        hb_paint_funcs_set_radial_gradient_func(f, &Radial, 0, 0);
        hb_paint_funcs_set_sweep_gradient_func(f, &Sweep, 0, 0);
        hb_paint_funcs_set_push_group_func(f, &PushGroup, 0, 0);
        hb_paint_funcs_set_pop_group_func(f, &PopGroup, 0, 0);
        hb_paint_funcs_make_immutable(f);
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
        uint total = hb_color_line_get_color_stops(colorLine, 0, null, null);
        var stops = new NativeColorStop[total];
        uint count = total;
        fixed (NativeColorStop* p = stops)
        {
            // SAFETY: room for total stops.
            hb_color_line_get_color_stops(colorLine, 0, &count, p);
        }
        return ((PaintExtend)hb_color_line_get_extend(colorLine),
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
        byte* bytes = hb_blob_get_data(blob, &length);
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
}

/// <summary>
/// The number of mismatching fonts (or cases) a differential suite tolerates: the 15.0 → 15.2 changes against
/// HarfBuzzSharp's native 15.0, and none against 15.2 (the version the port follows, <c>HB_ORACLE_LIB</c>).
/// </summary>
internal static class Baselines
{
    public static bool OracleIsSpecVersion => OracleNative.Version.StartsWith("15.2.", StringComparison.Ordinal);

    public static int For(int native150) => OracleIsSpecVersion ? 0 : native150;
}
