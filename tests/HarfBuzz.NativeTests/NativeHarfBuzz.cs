// Native HarfBuzz (through HarfBuzzSharp) as the oracle for the managed port.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hbs = HarfBuzzSharp;

namespace HarfBuzz.NativeTests;

/// <summary>One shaped glyph, in font units, as both engines report it.</summary>
public readonly record struct ShapedGlyph(uint Glyph, uint Cluster, int XAdvance, int YAdvance, int XOffset, int YOffset, uint Flags);

/// <summary>Everything that selects how a run is shaped; both engines get the same.</summary>
public sealed record ShapeRequest(uint[] Codepoints, Direction Direction, string? Language, ClusterLevel ClusterLevel, string[] Features)
{
    public string Options
    {
        get
        {
            var parts = new List<string>();
            if (Direction != Direction.Invalid)
            {
                parts.Add("--direction=" + Direction switch
                {
                    Direction.LeftToRight => "ltr",
                    Direction.RightToLeft => "rtl",
                    Direction.TopToBottom => "ttb",
                    Direction.BottomToTop => "btt",
                    Direction.Invalid => "",
                });
            }
            if (Language is not null)
            {
                parts.Add("--language=" + Language);
            }
            if (ClusterLevel != ClusterLevel.MonotoneGraphemes)
            {
                parts.Add("--cluster-level=" + (int)ClusterLevel);
            }
            if (Features.Length > 0)
            {
                parts.Add("--features=" + string.Join(',', Features));
            }
            return string.Join(' ', parts);
        }
    }

    public string Unicodes => string.Join(',', Codepoints.Select(c => $"U+{c:X4}"));

    public ShapeRequest WithCodepoints(uint[] codepoints) => this with { Codepoints = codepoints };
}

/// <summary>A font opened by native HarfBuzz from the same bytes the managed port reads.</summary>
public sealed unsafe partial class NativeFont : IDisposable
{
    private readonly Hbs.Blob _blob;
    private readonly Hbs.Face _face;
    private readonly Hbs.Font _font;

    public NativeFont(byte[] data, int index)
    {
        // SAFETY: the copy lives in native memory until HarfBuzz releases the blob.
        nint copy = (nint)NativeMemory.Alloc((nuint)Math.Max(1, data.Length));
        data.CopyTo(new Span<byte>((void*)copy, data.Length));
        _blob = new Hbs.Blob(copy, data.Length, Hbs.MemoryMode.ReadOnly, () => NativeMemory.Free((void*)copy));
        _face = new Hbs.Face(_blob, index);
        _font = new Hbs.Font(_face);
    }

    public static string Version => Marshal.PtrToStringUTF8(Native.hb_version_string()) ?? "?";

    public int GlyphCount => _face.GlyphCount;

    public int Upem => _face.UnitsPerEm;

    public bool TryGetNominalGlyph(uint unicode, out uint glyph) => _font.TryGetNominalGlyph(unicode, out glyph);

    public int HAdvance(uint glyph) => _font.GetHorizontalGlyphAdvance(glyph);

    public int VAdvance(uint glyph) => _font.GetVerticalGlyphAdvance(glyph);

    public bool TryGetHOrigin(uint glyph, out int x, out int y) => _font.TryGetHorizontalGlyphOrigin(glyph, out x, out y);

    public bool TryGetVOrigin(uint glyph, out int x, out int y) => _font.TryGetVerticalGlyphOrigin(glyph, out x, out y);

    public bool TryGetExtents(uint glyph, out GlyphExtents extents)
    {
        bool ok = _font.TryGetGlyphExtents(glyph, out Hbs.GlyphExtents e);
        extents = new GlyphExtents(e.XBearing, e.YBearing, e.Width, e.Height);
        return ok;
    }

    public bool TryGetHExtents(out FontExtents extents)
    {
        bool ok = _font.TryGetHorizontalFontExtents(out Hbs.FontExtents e);
        extents = new FontExtents(e.Ascender, e.Descender, e.LineGap);
        return ok;
    }

    /// <summary>
    /// Shapes on a pool thread with a time limit: HarfBuzz 15.0 (the HarfBuzzSharp build) can loop
    /// forever on some fonts (seen with in-house cursive-positioning fonts; 15.2 is fine), and a
    /// test run must not hang on it. A timed-out call keeps its pool thread.
    /// </summary>
    public ShapedGlyph[] Shape(ShapeRequest request)
    {
        if (_hung)
        {
            throw new NativeTimeoutException();
        }
        var task = Task.Run(() => ShapeCore(request));
        if (!task.Wait(TimeSpan.FromSeconds(10)))
        {
            _hung = true;
            throw new NativeTimeoutException();
        }
        return task.Result;
    }

    private volatile bool _hung;

    private ShapedGlyph[] ShapeCore(ShapeRequest request)
    {
        using var b = new Hbs.Buffer();
        b.AddCodepoints(request.Codepoints);
        b.ClusterLevel = (Hbs.ClusterLevel)(int)request.ClusterLevel;
        b.Flags = (Hbs.BufferFlags)(uint)ManagedFont.ShapeFlags;
        if (request.Direction != Direction.Invalid)
        {
            b.Direction = (Hbs.Direction)(int)request.Direction;
        }
        if (request.Language is not null)
        {
            b.Language = new Hbs.Language(request.Language);
        }
        b.GuessSegmentProperties();
        var features = new Hbs.Feature[request.Features.Length];
        for (int i = 0; i < features.Length; i++)
        {
            features[i] = Hbs.Feature.Parse(request.Features[i]);
        }
        _font.Shape(b, features);
        ReadOnlySpan<Hbs.GlyphInfo> info = b.GetGlyphInfoSpan();
        ReadOnlySpan<Hbs.GlyphPosition> pos = b.GetGlyphPositionSpan();
        var result = new ShapedGlyph[info.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new ShapedGlyph(info[i].Codepoint, info[i].Cluster, pos[i].XAdvance, pos[i].YAdvance, pos[i].XOffset, pos[i].YOffset,
                info[i].Mask & (uint)GlyphFlags.Defined);
        }
        return result;
    }

    /// <summary>Draws a glyph outline with <c>hb_font_draw_glyph</c>.</summary>
    public List<PathOp> Draw(uint glyph)
    {
        var ops = new List<PathOp>();
        GCHandle handle = GCHandle.Alloc(ops);
        try
        {
            // SAFETY: the draw funcs are immutable statics; the handle outlives the synchronous draw call.
            Native.hb_font_draw_glyph(_font.Handle, glyph, DrawFuncs.Instance, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return ops;
    }

    public void Dispose()
    {
        if (_hung)
        {
            // The hung call still uses the font; leak it rather than free memory under it.
            return;
        }
        _font.Dispose();
        _face.Dispose();
        _blob.Dispose();
    }

    private static class DrawFuncs
    {
        public static readonly nint Instance = Create();

        private static nint Create()
        {
            nint f = Native.hb_draw_funcs_create();
            Native.hb_draw_funcs_set_move_to_func(f, &MoveTo, 0, 0);
            Native.hb_draw_funcs_set_line_to_func(f, &LineTo, 0, 0);
            Native.hb_draw_funcs_set_quadratic_to_func(f, &QuadTo, 0, 0);
            Native.hb_draw_funcs_set_cubic_to_func(f, &CubicTo, 0, 0);
            Native.hb_draw_funcs_set_close_path_func(f, &Close, 0, 0);
            Native.hb_draw_funcs_make_immutable(f);
            return f;
        }

        private static List<PathOp> Ops(nint data) => (List<PathOp>)GCHandle.FromIntPtr(data).Target!;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void MoveTo(nint funcs, nint data, nint state, float x, float y, nint user) =>
            Ops(data).Add(new PathOp('M', x, y));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void LineTo(nint funcs, nint data, nint state, float x, float y, nint user) =>
            Ops(data).Add(new PathOp('L', x, y));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void QuadTo(nint funcs, nint data, nint state, float cx, float cy, float x, float y, nint user) =>
            Ops(data).Add(new PathOp('Q', x, y, cx, cy));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void CubicTo(nint funcs, nint data, nint state, float c1x, float c1y, float c2x, float c2y, float x, float y, nint user) =>
            Ops(data).Add(new PathOp('C', x, y, c1x, c1y, c2x, c2y));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Close(nint funcs, nint data, nint state, nint user) =>
            Ops(data).Add(new PathOp('Z', 0, 0));
    }

    private static partial class Native
    {
        private const string Lib = "libHarfBuzzSharp";

        [LibraryImport(Lib)]
        public static partial nint hb_version_string();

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
        public static partial void hb_font_draw_glyph(nint font, uint glyph, nint funcs, nint data);
    }
}

/// <summary>Native HarfBuzz did not finish shaping in time.</summary>
public sealed class NativeTimeoutException() : Exception("native HarfBuzz did not finish shaping within 10 s");

/// <summary>One path operation: end point, then control points (quadratic: 1, cubic: 2).</summary>
public readonly record struct PathOp(char Kind, float X, float Y, float C1X = 0, float C1Y = 0, float C2X = 0, float C2Y = 0)
{
    public bool Near(PathOp o, float tolerance) => Kind == o.Kind &&
        MathF.Abs(X - o.X) <= tolerance && MathF.Abs(Y - o.Y) <= tolerance &&
        MathF.Abs(C1X - o.C1X) <= tolerance && MathF.Abs(C1Y - o.C1Y) <= tolerance &&
        MathF.Abs(C2X - o.C2X) <= tolerance && MathF.Abs(C2Y - o.C2Y) <= tolerance;

    public override string ToString() => Kind switch
    {
        'Q' => FormattableString.Invariant($"Q{C1X:0.##},{C1Y:0.##} {X:0.##},{Y:0.##}"),
        'C' => FormattableString.Invariant($"C{C1X:0.##},{C1Y:0.##} {C2X:0.##},{C2Y:0.##} {X:0.##},{Y:0.##}"),
        'Z' => "Z",
        _ => FormattableString.Invariant($"{Kind}{X:0.##},{Y:0.##}"),
    };
}
