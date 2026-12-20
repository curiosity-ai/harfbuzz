// Port of hb_gpu_shader_source (hb-gpu.cc), hb_gpu_draw_shader_source (hb-gpu-draw.cc) and
// hb_gpu_paint_shader_source (hb-gpu-paint.cc), with the shader languages and stages of hb-gpu.h.
namespace HarfBuzz.Gpu;

/// <summary>Shader language of the hb-gpu sources (<c>hb_gpu_shader_lang_t</c>).</summary>
public enum GpuShaderLanguage
{
    /// <summary>Not a language.</summary>
    Invalid,

    /// <summary>GLSL (OpenGL 3.3, OpenGL ES 3.0, WebGL 2.0).</summary>
    Glsl,

    /// <summary>WGSL (WebGPU).</summary>
    Wgsl,

    /// <summary>MSL (Metal).</summary>
    Msl,

    /// <summary>HLSL (Direct3D).</summary>
    Hlsl,
}

/// <summary>Shader pipeline stage (<c>hb_gpu_shader_stage_t</c>).</summary>
public enum GpuShaderStage
{
    Vertex,
    Fragment,
}

/// <summary>
/// The shader sources that render <see cref="GpuDraw"/> and <see cref="GpuPaint"/> blobs. Assemble a
/// shader as a <c>#version</c> line (for GLSL), <see cref="GetSource"/>, then <see cref="GetDrawSource"/>
/// or <see cref="GetPaintSource"/> of the same stage, then your own <c>main</c>. The shared fragment
/// source declares the atlas (<c>hb_gpu_atlas</c>, an <c>isamplerBuffer</c> of RGBA16I texels, or an
/// <c>isampler2D</c> with <c>HB_GPU_ATLAS_2D</c> defined) and <c>hb_gpu_ppem</c>/<c>hb_gpu_stem_darken</c>;
/// the vertex source declares <c>hb_gpu_dilate</c>; the draw source <c>hb_gpu_draw</c> (coverage) and
/// the paint source <c>hb_gpu_paint</c> (premultiplied RGBA).
/// </summary>
public static class GpuShaders
{
    /// <summary>
    /// The shared helpers of both renderers for <paramref name="stage"/> (<c>hb_gpu_shader_source</c>),
    /// or null for <see cref="GpuShaderLanguage.Invalid"/> or an unknown value.
    /// </summary>
    public static string? GetSource(GpuShaderStage stage, GpuShaderLanguage language) => stage switch
    {
        GpuShaderStage.Fragment => language switch
        {
            GpuShaderLanguage.Glsl => GpuShaderSources.FragmentGlsl,
            GpuShaderLanguage.Msl => GpuShaderSources.FragmentMsl,
            GpuShaderLanguage.Wgsl => GpuShaderSources.FragmentWgsl,
            GpuShaderLanguage.Hlsl => GpuShaderSources.FragmentHlsl,
            GpuShaderLanguage.Invalid => null,
            _ => null,
        },
        GpuShaderStage.Vertex => language switch
        {
            GpuShaderLanguage.Glsl => GpuShaderSources.VertexGlsl,
            GpuShaderLanguage.Msl => GpuShaderSources.VertexMsl,
            GpuShaderLanguage.Wgsl => GpuShaderSources.VertexWgsl,
            GpuShaderLanguage.Hlsl => GpuShaderSources.VertexHlsl,
            GpuShaderLanguage.Invalid => null,
            _ => null,
        },
        _ => null,
    };

    /// <summary>
    /// The draw renderer's source for <paramref name="stage"/> (<c>hb_gpu_draw_shader_source</c>): empty for
    /// the vertex stage, so it can be concatenated unconditionally; null for an invalid language.
    /// </summary>
    public static string? GetDrawSource(GpuShaderStage stage, GpuShaderLanguage language) =>
        Renderer(stage, language, GpuShaderSources.DrawFragmentGlsl, GpuShaderSources.DrawFragmentMsl,
            GpuShaderSources.DrawFragmentWgsl, GpuShaderSources.DrawFragmentHlsl);

    /// <summary>
    /// The paint renderer's source for <paramref name="stage"/> (<c>hb_gpu_paint_shader_source</c>): empty
    /// for the vertex stage; null for an invalid language.
    /// </summary>
    public static string? GetPaintSource(GpuShaderStage stage, GpuShaderLanguage language) =>
        Renderer(stage, language, GpuShaderSources.PaintFragmentGlsl, GpuShaderSources.PaintFragmentMsl,
            GpuShaderSources.PaintFragmentWgsl, GpuShaderSources.PaintFragmentHlsl);

    private static string? Renderer(GpuShaderStage stage, GpuShaderLanguage language, string glsl, string msl, string wgsl, string hlsl) => stage switch
    {
        GpuShaderStage.Fragment => language switch
        {
            GpuShaderLanguage.Glsl => glsl,
            GpuShaderLanguage.Msl => msl,
            GpuShaderLanguage.Wgsl => wgsl,
            GpuShaderLanguage.Hlsl => hlsl,
            GpuShaderLanguage.Invalid => null,
            _ => null,
        },
        GpuShaderStage.Vertex => language switch
        {
            GpuShaderLanguage.Glsl or GpuShaderLanguage.Msl or GpuShaderLanguage.Wgsl or GpuShaderLanguage.Hlsl => "",
            GpuShaderLanguage.Invalid => null,
            _ => null,
        },
        _ => null,
    };
}
