// Port of test/api/test-subset-varc.c.
using System.Globalization;
using System.Text;
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

public sealed class SubsetVarcTests
{
    private static readonly Tag Varc = Tag.Create("VARC");

    private struct PathSink(StringBuilder sb) : IGlyphOutlineSink
    {
        private static string F(float v) => v.ToString("G9", CultureInfo.InvariantCulture);

        public readonly void MoveTo(float x, float y) => sb.Append('M').Append(F(x)).Append(',').Append(F(y));

        public readonly void LineTo(float x, float y) => sb.Append('L').Append(F(x)).Append(',').Append(F(y));

        public readonly void QuadraticTo(float cx, float cy, float x, float y) =>
            sb.Append('Q').Append(F(cx)).Append(',').Append(F(cy)).Append(' ').Append(F(x)).Append(',').Append(F(y));

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
            sb.Append('C').Append(F(c1x)).Append(',').Append(F(c1y)).Append(' ').Append(F(c2x)).Append(',').Append(F(c2y)).Append(' ')
                .Append(F(x)).Append(',').Append(F(y));

        public readonly void Close() => sb.Append('Z');
    }

    private static string DrawGlyph(Font font, uint gid)
    {
        StringBuilder sb = new();
        PathSink sink = new(sb);
        font.DrawGlyph(gid, ref sink);
        return sb.ToString();
    }

    private static string DrawUnicodeAt(Face face, uint unicode, params Variation[] variations)
    {
        Font font = new(face);
        font.SetVariations(variations);
        Assert.True(font.TryGetNominalGlyph(unicode, out uint gid));
        return DrawGlyph(font, gid);
    }

    private static string DrawUnicode(Face face, uint unicode) => DrawUnicodeAt(face, unicode);

    /// <summary>Baking gvar deltas changes floating-point summation order.</summary>
    private static void AssertPathsClose(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            int ie = NumberEnd(a, i), je = NumberEnd(b, j);
            if (ie != i || je != j)
            {
                Assert.True(ie != i && je != j);
                double x = double.Parse(a.AsSpan(i, ie - i), CultureInfo.InvariantCulture);
                double y = double.Parse(b.AsSpan(j, je - j), CultureInfo.InvariantCulture);
                Assert.True(Math.Abs(x - y) < 0.001, $"{x} vs {y}");
                i = ie;
                j = je;
            }
            else
            {
                Assert.Equal(a[i++], b[j++]);
            }
        }
        Assert.Equal(a.Length - i, b.Length - j);
    }

    private static int NumberEnd(string s, int i)
    {
        int k = i;
        if (k < s.Length && (s[k] == '-' || s[k] == '+')) k++;
        int digits = k;
        while (k < s.Length && (char.IsAsciiDigit(s[k]) || s[k] == '.')) k++;
        if (k == digits) return i;
        if (k < s.Length && (s[k] == 'E' || s[k] == 'e'))
        {
            k++;
            if (k < s.Length && (s[k] == '-' || s[k] == '+')) k++;
            while (k < s.Length && char.IsAsciiDigit(s[k])) k++;
        }
        return k;
    }

    private static void AssertHasVarc(Face face, bool expected) => Assert.Equal(expected, face.ReferenceTable(Varc).Length != 0);

    private static int VarcLength(Face face) => face.ReferenceTable(Varc).Length;

    private static Face SubsetVarc(Face face, uint unicode)
    {
        Set unicodes = new();
        unicodes.Add(unicode);
        return hb_subset_test_create_subset(face, hb_subset_test_create_input(unicodes));
    }

    [Fact]
    public void test_subset_varc_closure_and_remap()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        Face ac00 = SubsetVarc(face, 0xAC00);
        Assert.Equal(6, ac00.GlyphCount);
        AssertHasVarc(ac00, true);
        Assert.True(VarcLength(ac00) < VarcLength(face));
        Face ac01 = SubsetVarc(face, 0xAC01);
        Assert.Equal(8, ac01.GlyphCount);
        AssertHasVarc(ac01, true);
        Assert.True(VarcLength(ac01) < VarcLength(face));
    }

    [Fact]
    public void test_subset_varc_draw_equivalence()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        Face subset = SubsetVarc(face, 0xAC01);
        string sourcePath = DrawUnicode(face, 0xAC01);
        string subsetPath = DrawUnicode(subset, 0xAC01);
        Variation[] variations = [new(Tag.Create("wght"), 840.3f), new(Tag.Create("opsz"), 1f)];
        string variedSource = DrawUnicodeAt(face, 0xAC01, variations);
        string variedSubset = DrawUnicodeAt(subset, 0xAC01, variations);
        Assert.NotEqual("", sourcePath);
        Assert.Equal(sourcePath, subsetPath);
        Assert.NotEqual(sourcePath, variedSource);
        Assert.Equal(variedSource, variedSubset);
    }

    [Fact]
    public void test_subset_varc_condition_closure()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac01-conditional.ttf");
        Face subset = SubsetVarc(face, 0xAC01);
        // Closure conservatively retains components regardless of their condition.
        Assert.Equal(8, subset.GlyphCount);
        AssertHasVarc(subset, true);
    }

    [Fact]
    public void test_subset_varc_mismatched_coverage_and_records()
    {
        foreach (string font in (string[])["fonts/varc-coverage-longer.ttf", "fonts/varc-records-longer.ttf"])
        {
            Face subset = SubsetVarc(hb_test_open_font_file(font), 0xAC00);
            Assert.Equal(6, subset.GlyphCount);
            AssertHasVarc(subset, true);
        }
    }

    [Fact]
    public void test_subset_varc_no_variation_index()
    {
        foreach ((string font, uint unicode, int glyphCount) in ((string, uint, int)[])
                 [("fonts/varc-no-variation-index.ttf", 0xAC00, 6), ("fonts/varc-condition-no-variation-index.ttf", 0xAC01, 8)])
        {
            Face subset = SubsetVarc(hb_test_open_font_file(font), unicode);
            Assert.Equal(glyphCount, subset.GlyphCount);
            AssertHasVarc(subset, true);
        }
    }

    [Fact]
    public void test_subset_varc_retain_gids()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        SubsetInput input = new();
        input.Unicodes.Add(0xAC00);
        input.Flags = SubsetFlags.RetainGids;
        Face subset = hb_subset_test_create_subset(face, input);
        Assert.Equal(7, subset.GlyphCount);
        AssertHasVarc(subset, true);
        Font sourceFont = new(face), subsetFont = new(subset);
        Assert.True(sourceFont.TryGetNominalGlyph(0xAC00, out uint oldGid));
        Assert.True(subsetFont.TryGetNominalGlyph(0xAC00, out uint subsetGid));
        Assert.Equal(oldGid, subsetGid);
        string sourcePath = DrawGlyph(sourceFont, oldGid);
        Assert.NotEqual("", sourcePath);
        Assert.Equal(sourcePath, DrawGlyph(subsetFont, oldGid));
    }

    private static readonly string[] UnrelatedAxisFonts = ["fonts/varc-unrelated-axis.ttf", "fonts/varc-unrelated-axis-avar2.ttf"];
    private static readonly Tag[] VarcAxes = [Tag.Create("wght"), Tag.Create("opsz"), Tag.Create("0000"), Tag.Create("COND")];

    [Fact]
    public void test_subset_varc_fails_when_instancing()
    {
        foreach (string f in UnrelatedAxisFonts)
        {
            Face face = hb_test_open_font_file(f);
            foreach (Tag tag in VarcAxes)
            {
                for (int restrictRange = 0; restrictRange < 2; restrictRange++)
                {
                    SubsetInput input = new();
                    input.Unicodes.Add(0xAC01);
                    Assert.True(OtVar.TryFindAxisInfo(face, tag, out OtVarAxisInfo axis));
                    if (restrictRange != 0)
                        Assert.True(input.SetAxisRange(face, tag, axis.MinValue, (axis.DefaultValue + axis.MaxValue) / 2, axis.DefaultValue));
                    else
                        Assert.True(input.PinAxisToDefault(face, tag));
                    Assert.Null(Subsetter.SubsetFace(face, input));
                }
            }
            SubsetInput all = new();
            all.Unicodes.Add(0xAC01);
            Assert.True(all.PinAllAxesToDefault(face));
            Assert.Null(Subsetter.SubsetFace(face, all));
        }
    }

    [Fact]
    public void test_subset_varc_original_axis_ranges()
    {
        Tag dummy = Tag.Create("DUMY");
        foreach (string f in UnrelatedAxisFonts)
        {
            Face face = hb_test_open_font_file(f);
            for (int pin = 0; pin < 2; pin++)
            {
                SubsetInput NewInput()
                {
                    SubsetInput input = new();
                    input.Unicodes.Add(0xAC01);
                    if (pin != 0) Assert.True(input.PinAxisLocation(face, dummy, 0.5f));
                    return input;
                }

                Face expected = hb_subset_test_create_subset(face, NewInput());
                for (int request = 0; request <= VarcAxes.Length; request++)
                {
                    SubsetInput input = NewInput();
                    for (int i = 0; i < VarcAxes.Length; i++)
                    {
                        if (i != request && request != VarcAxes.Length) continue;
                        Assert.True(OtVar.TryFindAxisInfo(face, VarcAxes[i], out OtVarAxisInfo axis));
                        Assert.True(input.SetAxisRange(face, VarcAxes[i], axis.MinValue, axis.MaxValue, axis.DefaultValue));
                    }
                    Face subset = hb_subset_test_create_subset(face, input);
                    hb_subset_test_check(expected, subset, Varc.Value);
                    hb_subset_test_check(expected, subset, Tag.Create("fvar").Value);
                    Variation[] variations = [new(Tag.Create("wght"), 840.3f), new(Tag.Create("COND"), 0.75f), new(Tag.Create("0000"), -0.5f)];
                    AssertPathsClose(DrawUnicodeAt(subset, 0xAC01, variations), DrawUnicodeAt(expected, 0xAC01, variations));
                }
            }
        }
    }

    [Fact]
    public void test_subset_varc_instance_unrelated_axis()
    {
        Tag dummy = Tag.Create("DUMY");
        foreach (string f in UnrelatedAxisFonts)
        {
            Face face = hb_test_open_font_file(f);
            for (int mode = 0; mode < 3; mode++)
            {
                bool restrictRange = mode == 1;
                SubsetInput input = new();
                input.Unicodes.Add(0xAC01);
                if (mode == 2) input.Flags = SubsetFlags.RetainGids;
                if (restrictRange) Assert.True(input.SetAxisRange(face, dummy, 0, 1, 0.5f));
                else Assert.True(input.PinAxisLocation(face, dummy, 0.5f));
                Face subset = hb_subset_test_create_subset(face, input);
                AssertHasVarc(subset, true);
                Assert.Equal(OtVar.GetAxisCount(face) - (restrictRange ? 0 : 1), OtVar.GetAxisCount(subset));
                Assert.Equal(restrictRange, OtVar.TryFindAxisInfo(subset, dummy, out OtVarAxisInfo axis));
                if (restrictRange)
                {
                    Assert.Equal(0f, axis.MinValue);
                    Assert.Equal(0.5f, axis.DefaultValue);
                    Assert.Equal(1f, axis.MaxValue);
                }
                Assert.True(OtVar.TryFindAxisInfo(subset, Tag.Create("wght"), out axis));
                Assert.Equal(restrictRange ? 2 : 1, axis.AxisIndex);
                for (int sample = 0; sample < 8; sample++)
                {
                    Variation[] variations =
                    [
                        new(dummy, restrictRange && (sample & 1) != 0 ? 1f : 0.5f),
                        new(Tag.Create("wght"), (sample & 2) != 0 ? 840.3f : 356.5f),
                        new(Tag.Create("opsz"), (sample & 1) != 0 ? 1f : 0f),
                        new(Tag.Create("COND"), (sample & 4) != 0 ? 1f : 0f),
                    ];
                    string sourcePath = DrawUnicodeAt(face, 0xAC01, variations);
                    Assert.NotEqual("", sourcePath);
                    AssertPathsClose(DrawUnicodeAt(subset, 0xAC01, variations), sourcePath);
                }
            }
        }
    }

    [Fact]
    public void test_subset_varc_instance_without_varc_glyphs()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        SubsetInput input = new();
        input.Glyphs.Add(0);
        Assert.True(input.PinAxisToDefault(face, Tag.Create("wght")));
        Face subset = hb_subset_test_create_subset(face, input);
        AssertHasVarc(subset, false);
        Assert.Equal(OtVar.GetAxisCount(face) - 1, OtVar.GetAxisCount(subset));
    }

    [Fact]
    public void test_subset_varc_can_be_explicitly_dropped_when_instancing()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        Set unicodes = new();
        unicodes.Add(0xAC00);
        SubsetInput input = hb_subset_test_create_input(unicodes);
        input.DropTables.Add(Varc.Value);
        Assert.True(input.PinAxisLocation(face, Tag.Create("wght"), 400));
        AssertHasVarc(hb_subset_test_create_subset(face, input), false);
    }

    private static SubsetInput CreateVarcNoSubsetInput(bool retainGids)
    {
        SubsetInput input = new();
        input.Unicodes.Add(0xAC00);
        input.NoSubsetTables.Add(Varc.Value);
        if (retainGids) input.Flags = SubsetFlags.RetainGids;
        return input;
    }

    [Fact]
    public void test_subset_varc_passthrough_requires_retained_gids()
    {
        Face face = hb_test_open_font_file("fonts/varc-ac00-ac01.ttf");
        Assert.Null(Subsetter.SubsetFace(face, CreateVarcNoSubsetInput(false)));
        AssertHasVarc(hb_subset_test_create_subset(face, CreateVarcNoSubsetInput(true)), true);
        // Even an unrelated pin cannot renumber axes in a passthrough table.
        SubsetInput input = CreateVarcNoSubsetInput(true);
        Assert.True(input.PinAxisToDefault(face, Tag.Create("0005")));
        Assert.Null(Subsetter.SubsetFace(face, input));
    }

    [Fact]
    public void test_subset_varc_overlapping_records()
    {
        // Three glyphs whose VARC records share bytes: walking every record must not cost more than the INDEX.
        byte[] maxp = [0, 0, 0x50, 0, 0, 3];
        byte[][] coverages =
        [
            [0, 2, 0, 1, 0, 0, 0, 2, 0, 0], // format 2, glyphs 0..2 -> records 0..2: caught by the closure
            [0, 1, 0, 3, 0, 0, 0, 0, 0, 0], // format 1, glyph 0 three times: caught by the table subsetter
        ];
        byte[] varc =
        [
            0, 1, 0, 0, 0, 0, 0, 24, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 34,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // coverage, filled in below
            0, 0, 0, 3, 1, // INDEX: count 3, offSize 1
            1, 31, 1, 31, // records 0 and 2 are the same 30 bytes
            0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0, 2,
            0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0, 2, 0, 0, 2,
        ];
        foreach (byte[] coverage in coverages)
        {
            coverage.CopyTo(varc, 24);
            Face face = Face.CreateBuilder();
            face.BuilderAddTable(Tag.Create("maxp"), maxp);
            face.BuilderAddTable(Varc, varc.ToArray());
            SubsetInput input = new();
            input.Glyphs.AddRange(0, 2);
            Assert.Null(Subsetter.SubsetFace(face, input));
        }
    }
}
