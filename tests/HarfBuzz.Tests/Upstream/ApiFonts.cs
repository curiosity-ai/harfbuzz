namespace HarfBuzz.Tests.Upstream;

/// <summary>The fonts of upstream's test/api suite (<c>hb_test_open_font_file</c>).</summary>
internal static class ApiFonts
{
    /// <summary>.references/harfbuzz/test.</summary>
    public static string TestRoot => Path.GetDirectoryName(Path.GetDirectoryName(ShapeSuite.ShapeTestFiles.ReferenceRoot))!;

    /// <summary>A path relative to test/api, as upstream's tests name them ("fonts/x.ttf").</summary>
    public static string PathOf(string relative) => Path.GetFullPath(Path.Combine(TestRoot, "api", relative));

    public static Face Face(string relative, int index = 0) => new(File.ReadAllBytes(PathOf(relative)), index);

    public static Font Font(string relative, int index = 0) => new(Face(relative, index));

    public static uint T(string tag) => Tag.Create(tag).Value;
}
