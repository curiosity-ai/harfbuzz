namespace HarfBuzz.Tests;

/// <summary>
/// <c>hb_feature_from_string</c> / <c>hb_variation_from_string</c> numbers as HarfBuzz reads them (<c>hb_parse_int</c>:
/// out-of-range values fail rather than clamp; <c>hb_parse_double</c>: HarfBuzz's own parser). Expected values are
/// native 15.2's.
/// </summary>
public sealed class FeatureParsingTests
{
    public static TheoryData<string, bool, uint, uint, uint> FeatureCases => new()
    {
        { "kern=99999999999", false, 0, 0, 0 },
        { "kern[99999999999]", false, 0, 0, 0 },
        { "kern=2147483648", false, 0, 0, 0 },
        { "kern=2147483647", true, 2147483647, 0, uint.MaxValue },
        { "kern=-2147483648", true, 2147483648, 0, uint.MaxValue },
        { "kern=-2147483649", false, 0, 0, 0 },
        { "kern=-1", true, uint.MaxValue, 0, uint.MaxValue },
        { "kern[-1:]", true, 1, uint.MaxValue, uint.MaxValue },
        { "kern[1:+2]", true, 1, 1, 2 },
        { "kern=0x10", false, 0, 0, 0 },
        { "kern[ 1 : 2 ]", true, 1, 1, 2 },
    };

    [Theory]
    [MemberData(nameof(FeatureCases))]
    public void FeatureNumbersParseLikeHarfBuzz(string s, bool ok, uint value, uint start, uint end)
    {
        Assert.Equal(ok, Feature.TryParse(s, out Feature f));
        if (ok)
        {
            Assert.Equal((value, start, end), (f.Value, f.Start, f.End));
        }
    }

    public static TheoryData<string, bool, float> VariationCases => new()
    {
        { "wght=1e", false, 0 },
        { "wght=1.5.3", false, 0 },
        { "wght=0.30000000000000004441", true, 0.30000001192092896f },
        { "wght=123456789012345678901234567890", true, 1.2345678918272927e+29f },
        { "wght=1e400", true, float.PositiveInfinity },
        { "wght=+.5e1", true, 5 },
        { "wght=1e-5", true, 9.999999747378752e-06f },
    };

    [Theory]
    [MemberData(nameof(VariationCases))]
    public void VariationNumbersParseLikeHarfBuzz(string s, bool ok, float value)
    {
        Assert.Equal(ok, Variation.TryParse(s, out Variation v));
        if (ok)
        {
            Assert.Equal(value, v.Value);
        }
    }
}
