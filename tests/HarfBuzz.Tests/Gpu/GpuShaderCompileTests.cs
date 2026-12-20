using System.Diagnostics;
using HarfBuzz.Gpu;

namespace HarfBuzz.Tests.Gpu;

/// <summary>
/// The GLSL sources assemble into shaders that compile, as hb-gpu.cc documents (<c>#version</c>, shared
/// source, renderer source, caller's <c>main</c>), with glslangValidator when it is installed.
/// </summary>
public sealed class GpuShaderCompileTests
{
    private static string? FindValidator()
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (string name in new[] { "glslangValidator", "glslangValidator.exe" })
            {
                string p = Path.Combine(dir, name);
                if (File.Exists(p))
                {
                    return p;
                }
            }
        }
        return null;
    }

    private const string DrawMain = """
        in vec2 v_texcoord;
        flat in uint v_glyphLoc;
        out vec4 fragColor;
        void main () {
          float coverage = hb_gpu_draw (v_texcoord, v_glyphLoc);
          float ppem = hb_gpu_ppem (v_texcoord, v_glyphLoc);
          fragColor = vec4 (0.0, 0.0, 0.0, hb_gpu_stem_darken (coverage, 0.0, ppem));
        }
        """;

    private const string PaintMain = """
        uniform vec4 u_foreground;
        in vec2 v_texcoord;
        flat in uint v_glyphLoc;
        out vec4 fragColor;
        void main () {
          float cov;
          fragColor = hb_gpu_paint (v_texcoord, v_glyphLoc, u_foreground, cov);
        }
        """;

    private const string VertexMain = """
        uniform mat4 u_matViewProjection;
        uniform vec2 u_viewport;
        in vec2 a_position;
        in vec2 a_texcoord;
        in vec2 a_normal;
        in float a_emPerPos;
        in uint a_glyphLoc;
        out vec2 v_texcoord;
        flat out uint v_glyphLoc;
        void main () {
          vec2 pos = a_position;
          vec2 tex = a_texcoord;
          vec4 jac = vec4 (a_emPerPos, 0.0, 0.0, -a_emPerPos);
          hb_gpu_dilate (pos, tex, a_normal, jac, u_matViewProjection, u_viewport);
          gl_Position = u_matViewProjection * vec4 (pos, 0.0, 1.0);
          v_texcoord = tex;
          v_glyphLoc = a_glyphLoc;
        }
        """;

    [Theory]
    [InlineData("draw", "frag")]
    [InlineData("paint", "frag")]
    [InlineData("draw", "vert")]
    [InlineData("paint", "vert")]
    public void GlslCompiles(string renderer, string stage)
    {
        string? validator = FindValidator();
        Assert.SkipWhen(validator is null, "glslangValidator is not installed");
        GpuShaderStage s = stage == "vert" ? GpuShaderStage.Vertex : GpuShaderStage.Fragment;
        string source = "#version 330\n"
            + GpuShaders.GetSource(s, GpuShaderLanguage.Glsl)
            + (renderer == "draw" ? GpuShaders.GetDrawSource(s, GpuShaderLanguage.Glsl) : GpuShaders.GetPaintSource(s, GpuShaderLanguage.Glsl))
            + (s == GpuShaderStage.Vertex ? VertexMain : renderer == "draw" ? DrawMain : PaintMain);
        string dir = Path.Combine(Path.GetTempPath(), "hb-gpu-glsl-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"{renderer}.{stage}");
        File.WriteAllText(file, source);
        using var p = Process.Start(new ProcessStartInfo(validator!, $"\"{file}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, output);
    }
}
