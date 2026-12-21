using HarfBuzz.Subset;

namespace HarfBuzz.Tests.Upstream.Subset;

/// <summary>
/// <c>hb_subset_axis_range_from_string</c> beyond test-subset.c's cases (which <c>SubsetTests</c> ports): numbers are
/// read as <c>hb_parse_double</c> does (spaces skipped, the longest number prefix) and parts past the third are
/// ignored; the expected values are native 15.2's. And <c>hb_subset_axis_range_to_string</c>.
/// </summary>
public sealed class SubsetAxisRangeStringTests
{
    public static TheoryData<string, bool, float, float, float> FromStringCases => new()
    {
        { "1:2:3:4", true, 1, 2, 3 },
        { " 5", true, 5, 5, 5 },
        { "5abc", true, 5, 5, 5 },
        { "1e", true, 1, 1, 1 },
        { "1:2x:3", true, 1, 2, 3 },
        { ".5:", true, 0.5f, float.NaN, float.NaN },
        { "+", false, float.NaN, float.NaN, float.NaN },
        { "1:2:3,", true, 1, 2, 3 },
        { "::", true, float.NaN, float.NaN, float.NaN },
        { " 1 : 2 ", true, 1, float.NaN, 2 },
        { "0.1234567890123456789", true, 0.12345679104328156f, 0.12345679104328156f, 0.12345679104328156f },
    };

    [Theory]
    [MemberData(nameof(FromStringCases))]
    public void FromStringReadsLikeHarfBuzz(string s, bool ok, float min, float def, float max)
    {
        Assert.Equal(ok, SubsetInput.TryParseAxisRange(s, out float gotMin, out float gotMax, out float gotDef));
        if (ok)
        {
            Assert.Equal(min, gotMin);
            Assert.Equal(def, gotDef);
            Assert.Equal(max, gotMax);
        }
    }

    [Fact]
    public void ToStringWritesMinDefaultMaxInPercentG()
    {
        var input = new SubsetInput();
        Assert.Null(input.AxisRangeToString(Tag.Create("wght")));
        input.AxesLocation[Tag.Create("wght").Value] = new AxisRange(100, 400.5f, 900);
        input.AxesLocation[Tag.Create("wdth").Value] = AxisRange.Pin(1234567);
        Assert.Equal("100:400.5:900", input.AxisRangeToString(Tag.Create("wght")));
        Assert.Equal("1.23457e+06:1.23457e+06:1.23457e+06", input.AxisRangeToString(Tag.Create("wdth")));
        Assert.True(SubsetInput.TryParseAxisRange(input.AxisRangeToString(Tag.Create("wght"))!, out float min, out float max, out float def));
        Assert.Equal((100f, 400.5f, 900f), (min, def, max));
    }
}
