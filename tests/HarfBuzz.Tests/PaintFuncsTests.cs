using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>
/// The hb_paint_funcs callbacks that have defaults (fill_glyph, push_group_for, push_clip_path_start/end):
/// COLR calls them where HarfBuzz 15.2 does (fill_glyph for COLRv0 layers and solid PaintGlyph, push_group_for
/// around PaintComposite), and implementers that leave them out see the decomposition they saw before.
/// </summary>
public class PaintFuncsTests
{
    private static string ApiFont(string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name);

    private static Font Load(string name) => new(new Face(File.ReadAllBytes(ApiFont(name)), 0));

    /// <summary>Records calls; with <c>full</c>, also implements fill_glyph and push_group_for.</summary>
    private class Recorder : IPaintFuncs
    {
        public List<string> Calls { get; } = [];

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) => Calls.Add($"transform {xx} {yx} {xy} {yy} {dx} {dy}");

        public void PopTransform() => Calls.Add("pop_transform");

        public bool ColorGlyph(uint glyph, Font font) => false;

        public void PushClipGlyph(uint glyph, Font font) => Calls.Add($"clip {glyph}");

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => Calls.Add("clip_rect");

        public void PopClip() => Calls.Add("pop_clip");

        public void Color(bool isForeground, Color color) => Calls.Add($"color {(isForeground ? "fg" : color.ToString())}");

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => Calls.Add("linear");

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) => Calls.Add("radial");

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => Calls.Add("sweep");

        public void PushGroup() => Calls.Add("group");

        public void PopGroup(CompositeMode mode) => Calls.Add($"pop_group {mode}");

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    private sealed class FullRecorder : Recorder, IPaintFuncs
    {
        public void FillGlyph(uint glyph, Font font, bool isForeground, Color color) =>
            Calls.Add($"fill {glyph} {(isForeground ? "fg" : color.ToString())}");

        public void PushGroupFor(CompositeMode mode) => Calls.Add($"group_for {mode}");
    }

    /// <summary>A struct that leaves the defaults out and keeps its counts in fields (lost if a boxed copy got the calls).</summary>
    private struct CountingPaint : IPaintFuncs
    {
        public int Colors, Clips, Groups, Depth, MaxDepth;

        public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
        {
        }

        public readonly void PopTransform()
        {
        }

        public readonly bool ColorGlyph(uint glyph, Font font) => false;

        public void PushClipGlyph(uint glyph, Font font)
        {
            Clips++;
            MaxDepth = Math.Max(MaxDepth, ++Depth);
        }

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => MaxDepth = Math.Max(MaxDepth, ++Depth);

        public void PopClip() => Depth--;

        public void Color(bool isForeground, Color color) => Colors++;

        public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;

        public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
        }

        public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
        {
        }

        public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
        {
        }

        public void PushGroup() => Groups++;

        public readonly void PopGroup(CompositeMode mode)
        {
        }

        public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    /// <summary>A struct that implements fill_glyph and push_group_for itself.</summary>
    private struct FullCountingPaint : IPaintFuncs
    {
        public int Fills, GroupsFor, Other;

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
        {
        }

        public void PopTransform()
        {
        }

        public readonly bool ColorGlyph(uint glyph, Font font) => false;

        public void PushClipGlyph(uint glyph, Font font) => Other++;

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
        {
        }

        public void PopClip()
        {
        }

        public void Color(bool isForeground, Color color) => Other++;

        public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
        }

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
        {
        }

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
        {
        }

        public void PushGroup() => Other++;

        public void PopGroup(CompositeMode mode)
        {
        }

        public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }

        public void FillGlyph(uint glyph, Font font, bool isForeground, Color color) => Fills++;

        public void PushGroupFor(CompositeMode mode) => GroupsFor++;
    }

    /// <summary>The full trace with fill_glyph and push_group_for expanded the way their defaults do.</summary>
    private static List<string> Expand(List<string> calls)
    {
        var r = new List<string>();
        foreach (string c in calls)
        {
            string[] parts = c.Split(' ');
            if (parts[0] == "fill")
            {
                r.Add($"clip {parts[1]}");
                r.Add($"color {parts[2]}");
                r.Add("pop_clip");
            }
            else if (parts[0] == "group_for")
            {
                r.Add("group");
            }
            else
            {
                r.Add(c);
            }
        }
        return r;
    }

    [Theory]
    [InlineData("COLRv0.extents.ttf")]
    [InlineData("test_glyphs-glyf_colr_1.ttf")]
    [InlineData("noto_handwriting-cff2_colr_1.otf")]
    public void DefaultsDecomposeAsBefore(string name)
    {
        Font font = Load(name);
        int fills = 0, groupsFor = 0;
        for (uint g = 0; g < font.Face.GlyphCount; g++)
        {
            var plain = new Recorder();
            font.PaintGlyph(g, ref plain, 0, Color.Black);
            var full = new FullRecorder();
            font.PaintGlyph(g, ref full, 0, Color.Black);
            Assert.Equal(plain.Calls, Expand(full.Calls));
            fills += full.Calls.Count(c => c.StartsWith("fill ", StringComparison.Ordinal));
            groupsFor += full.Calls.Count(c => c.StartsWith("group_for ", StringComparison.Ordinal));

            var counting = new CountingPaint();
            font.PaintGlyph(g, ref counting, 0, Color.Black);
            Assert.Equal(plain.Calls.Count(c => c.StartsWith("color ", StringComparison.Ordinal)), counting.Colors);
            Assert.Equal(plain.Calls.Count(c => c.StartsWith("clip ", StringComparison.Ordinal)), counting.Clips);
            Assert.Equal(plain.Calls.Count(c => c == "group"), counting.Groups);
            Assert.Equal(0, counting.Depth);

            var fullCounting = new FullCountingPaint();
            font.PaintGlyph(g, ref fullCounting, 0, Color.Black);
            Assert.Equal(full.Calls.Count(c => c.StartsWith("fill ", StringComparison.Ordinal)), fullCounting.Fills);
            Assert.Equal(full.Calls.Count(c => c.StartsWith("group_for ", StringComparison.Ordinal)), fullCounting.GroupsFor);
        }
        Assert.True(fills > 0);
        if (name != "COLRv0.extents.ttf")
        {
            Assert.True(groupsFor > 0 || name.StartsWith("noto", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ColrV0LayersAreGlyphFills()
    {
        Font font = Load("COLRv0.extents.ttf");
        var full = new FullRecorder();
        font.PaintGlyph(1, ref full, 0, Color.Black);
        Assert.Contains(full.Calls, c => c.StartsWith("fill ", StringComparison.Ordinal));
        Assert.DoesNotContain(full.Calls, c => c.StartsWith("clip ", StringComparison.Ordinal));
    }

    [Fact]
    public void CompositeGroupsCarryTheirModes()
    {
        Font font = Load("test_glyphs-glyf_colr_1.ttf");
        for (uint g = 0; g < font.Face.GlyphCount; g++)
        {
            var full = new FullRecorder();
            font.PaintGlyph(g, ref full, 0, Color.Black);
            int i = full.Calls.FindIndex(c => c.StartsWith("group_for ", StringComparison.Ordinal));
            if (i < 0)
            {
                continue;
            }
            // push_group_for(SRC_OVER) around the backdrop, then push_group_for(mode) around the source, popped as
            // pop_group(mode), pop_group(SRC_OVER).
            Assert.Equal("group_for SrcOver", full.Calls[i]);
            string inner = full.Calls.Skip(i + 1).First(c => c.StartsWith("group_for ", StringComparison.Ordinal));
            string mode = inner["group_for ".Length..];
            int popInner = full.Calls.IndexOf($"pop_group {mode}");
            Assert.True(popInner > i);
            Assert.Equal("pop_group SrcOver", full.Calls[popInner + 1]);
            return;
        }
        Assert.Fail("no PaintComposite glyph");
    }

    [Fact]
    public void PathClipsAreUnsupportedByDefault()
    {
        IPaintFuncs p = new Recorder();
        Assert.Null(p.PushClipPathStart());
        p.PushClipPathEnd();
    }
}
