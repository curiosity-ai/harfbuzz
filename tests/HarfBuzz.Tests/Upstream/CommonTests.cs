// Port of test/api/test-common.c and test/api/test-version.c.
namespace HarfBuzz.Tests.Upstream;

public sealed class CommonTests
{
    [Fact]
    public void test_types_direction()
    {
        Assert.Equal(0, (int)Direction.Invalid);
        Assert.NotEqual(0, (int)Direction.LeftToRight);
        Assert.True(Direction.LeftToRight.IsHorizontal() && Direction.RightToLeft.IsHorizontal());
        Assert.False(Direction.TopToBottom.IsHorizontal() || Direction.BottomToTop.IsHorizontal() || Direction.Invalid.IsHorizontal());
        Assert.True(Direction.TopToBottom.IsVertical() && Direction.BottomToTop.IsVertical());
        Assert.False(Direction.LeftToRight.IsVertical() || Direction.RightToLeft.IsVertical() || Direction.Invalid.IsVertical());
        Assert.True(Direction.LeftToRight.IsForward() && Direction.TopToBottom.IsForward());
        Assert.False(Direction.RightToLeft.IsForward() || Direction.BottomToTop.IsForward() || Direction.Invalid.IsForward());
        Assert.True(Direction.RightToLeft.IsBackward() && Direction.BottomToTop.IsBackward());
        Assert.False(Direction.LeftToRight.IsBackward() || Direction.TopToBottom.IsBackward() || Direction.Invalid.IsBackward());
        Assert.True(Direction.LeftToRight.IsValid() && Direction.TopToBottom.IsValid() && Direction.RightToLeft.IsValid() && Direction.BottomToTop.IsValid());
        Assert.False(Direction.Invalid.IsValid());
        Assert.False(unchecked((Direction)0x78).IsValid());
        Assert.Equal(Direction.RightToLeft, Direction.LeftToRight.Reverse());
        Assert.Equal(Direction.LeftToRight, Direction.RightToLeft.Reverse());
        Assert.Equal(Direction.BottomToTop, Direction.TopToBottom.Reverse());
        Assert.Equal(Direction.TopToBottom, Direction.BottomToTop.Reverse());

        Assert.Equal(Direction.Invalid, DirectionExtensions.Parse(null));
        Assert.Equal(Direction.Invalid, DirectionExtensions.Parse(""));
        Assert.Equal(Direction.Invalid, DirectionExtensions.Parse("t".AsSpan(0, 0)));
        Assert.Equal(Direction.Invalid, DirectionExtensions.Parse("x"));
        Assert.Equal(Direction.RightToLeft, DirectionExtensions.Parse("r"));
        Assert.Equal(Direction.RightToLeft, DirectionExtensions.Parse("rtl"));
        Assert.Equal(Direction.RightToLeft, DirectionExtensions.Parse("RtL"));
        Assert.Equal(Direction.RightToLeft, DirectionExtensions.Parse("right-to-left"));
        Assert.Equal(Direction.TopToBottom, DirectionExtensions.Parse("ttb"));

        Assert.Equal("ltr", Direction.LeftToRight.ToHbString());
        Assert.Equal("rtl", Direction.RightToLeft.ToHbString());
        Assert.Equal("ttb", Direction.TopToBottom.ToHbString());
        Assert.Equal("btt", Direction.BottomToTop.ToHbString());
        Assert.Equal("invalid", Direction.Invalid.ToHbString());
    }

    [Fact]
    public void test_types_tag()
    {
        Assert.Equal(0u, default(Tag).Value);
        Assert.Equal(0x61426344u, Tag.Create('a', 'B', 'c', 'D').Value);
        Assert.Equal(0x61426344u, Tag.FromString("aBcDe").Value);
        Assert.Equal(0x61426344u, Tag.FromString("aBcD").Value);
        Assert.Equal(0x61426320u, Tag.FromString("aBc").Value);
        Assert.Equal(0x61422020u, Tag.FromString("aB").Value);
        Assert.Equal(0x61202020u, Tag.FromString("a").Value);
        Assert.Equal(0x61202020u, Tag.FromString("aBcDe".AsSpan(0, 1)).Value);
        Assert.Equal(0x61422020u, Tag.FromString("aBcDe".AsSpan(0, 2)).Value);
        Assert.Equal(0x61426320u, Tag.FromString("aBcDe".AsSpan(0, 3)).Value);
        Assert.Equal(0x61426344u, Tag.FromString("aBcDe".AsSpan(0, 4)).Value);
        Assert.Equal(0u, Tag.FromString("").Value);
        Assert.Equal(0u, Tag.FromString("x".AsSpan(0, 0)).Value);
        Assert.Equal(0u, Tag.FromString(null).Value);
    }

    [Fact]
    public void test_types_script()
    {
        uint arab = Tag.Create("arab").Value, Arab = Tag.Create("Arab").Value, ARAB = Tag.Create("ARAB").Value;
        uint Hrkt = Tag.Create("Hrkt").Value, wWyZ = Tag.Create("wWyZ").Value, Wwyz = Tag.Create("Wwyz").Value, x123 = Tag.Create("x123").Value;

        Assert.Equal(0u, Script.Invalid.Tag);
        Assert.NotEqual(Script.Arabic, Script.Latin);
        Assert.Equal(Script.Invalid, Script.Parse(null));
        Assert.Equal(Script.Invalid, Script.Parse(""));
        Assert.Equal(Script.Invalid, Script.Parse("x".AsSpan(0, 0)));
        Assert.Equal(Script.Unknown, Script.Parse("x"));
        Assert.Equal(Script.Arabic, Script.Parse("arab"));
        Assert.Equal(Script.Arabic, Script.Parse("Arab"));
        Assert.Equal(Script.Arabic, Script.Parse("ARAB"));
        Assert.Equal(Script.Arabic, Script.Parse("Arabic"));
        Assert.NotEqual(Script.Arabic, Script.Parse("Arabic".AsSpan(0, 3)));
        Assert.Equal(new Script(Hrkt), Script.Parse("Hrkt"));
        Assert.Equal(Script.Arabic, Script.FromIso15924Tag(arab));
        Assert.Equal(Script.Arabic, Script.FromIso15924Tag(Arab));
        Assert.Equal(Script.Arabic, Script.FromIso15924Tag(ARAB));
        Assert.NotEqual(Script.Unknown, Script.Parse("wWyZ"));
        Assert.NotEqual(Script.Unknown, Script.FromIso15924Tag(wWyZ));
        Assert.Equal(Script.Unknown, Script.Parse("x123"));
        Assert.Equal(Script.Unknown, Script.FromIso15924Tag(x123));
        Assert.Equal(Arab, Script.Arabic.Tag);
        Assert.Equal(Hrkt, Script.Parse("Hrkt").Tag);
        Assert.Equal(Wwyz, Script.FromIso15924Tag(wWyZ).Tag);
        Assert.Equal(Direction.LeftToRight, Script.Latin.HorizontalDirection);
        Assert.Equal(Direction.RightToLeft, Script.Arabic.HorizontalDirection);
        Assert.Equal(Direction.Invalid, Script.FromIso("Ital").HorizontalDirection);
        Assert.Equal(Direction.LeftToRight, Script.FromIso15924Tag(wWyZ).HorizontalDirection);
    }

    [Fact]
    public void test_types_language()
    {
        Language fa = Language.FromString("fa"), faIR = Language.FromString("fa_IR"), faIr = Language.FromString("fa-ir"), en = Language.FromString("en");
        Assert.True(Language.Invalid.IsInvalid);
        Assert.False(fa.IsInvalid);
        Assert.False(faIR.IsInvalid);
        Assert.Equal(faIR, faIr);
        Assert.NotEqual(en, fa);

        string longTag = new('a', 299);
        Language capped = Language.FromString(longTag);
        Assert.Equal(255, capped.ToString().Length);
        Assert.Equal(capped, Language.FromString(longTag.AsSpan(0, 255)));
        Assert.Equal(capped, Language.FromString(longTag.AsSpan(0, 256)));
        Assert.Equal(254, Language.FromString(longTag.AsSpan(0, 254)).ToString().Length);

        Assert.Equal(en, Language.FromString("en"));
        Assert.Equal(en, Language.FromString("eN"));
        Assert.Equal(en, Language.FromString("Enx".AsSpan(0, 2)));
        Assert.True(Language.FromString(null).IsInvalid);
        Assert.True(Language.FromString("").IsInvalid);
        Assert.True(Language.FromString("en".AsSpan(0, 0)).IsInvalid);
        Assert.False(Language.FromString("en".AsSpan(0, 1)).IsInvalid);
        Assert.Null(Language.Invalid.Value);
        Assert.False(Language.Default.IsInvalid);
    }

    [Theory]
    [InlineData("abcd", "abcd")]
    [InlineData("abcd=1", "abcd")]
    [InlineData("+abcd", "abcd")]
    [InlineData("abcd=0", "-abcd")]
    [InlineData("-abcd", "-abcd")]
    [InlineData("abcd=2", "abcd=2")]
    [InlineData("+abcd=2", "abcd=2")]
    [InlineData("-abcd=2", "abcd=2")]
    [InlineData("\"abcd\" on", "abcd")]
    [InlineData("\"abcd\" off", "-abcd")]
    [InlineData("\"abcd\" 1", "abcd")]
    [InlineData("\"abcd\" 0", "-abcd")]
    [InlineData("\"abcd\" 2", "abcd=2")]
    [InlineData("abcd[0]", "abcd[]")]
    [InlineData("abcd[1]", "abcd[1]")]
    [InlineData("abcd[1]=1", "abcd[1]")]
    [InlineData("abcd[1]=2", "abcd[1]=2")]
    [InlineData("abcd[1]=0", "-abcd[1]")]
    [InlineData("abcd[]", "abcd")]
    [InlineData("abcd[:]", "abcd")]
    [InlineData("abcd[1:]", "abcd[1:]")]
    [InlineData("abcd[:1]", "abcd[]")]
    [InlineData("abcd[1:3]", "abcd[1:3]")]
    [InlineData("abcd[1:2]=1", "abcd[1]")]
    [InlineData("abcd[1:4]=2", "abcd[1:4]=2")]
    public void test_types_feature(string input, string expected)
    {
        Assert.True(Feature.TryParse(input, out Feature feature));
        Assert.Equal(expected, feature.ToString());
    }

    [Theory]
    [InlineData("wght=500", "wght=500")]
    [InlineData("wdth = 87.5", "wdth=87.5")]
    [InlineData("slnt=-0.000012", "slnt=-1.2e-05")]
    [InlineData("opsz=1234567", "opsz=1.23457e+06")]
    public void VariationToString(string input, string expected)
    {
        Assert.True(Variation.TryParse(input, out Variation v));
        Assert.Equal(expected, v.ToString());
    }

    [Fact]
    public void test_version()
    {
        (int major, int minor, int micro) = (HarfBuzzVersion.Major, HarfBuzzVersion.Minor, HarfBuzzVersion.Micro);
        Assert.Equal(HarfBuzzVersion.String, $"{major}.{minor}.{micro}");
        Assert.True(HarfBuzzVersion.AtLeast(major, minor, micro));
        Assert.True(HarfBuzzVersion.AtLeast(major - 1, minor, micro));
        if (minor != 0)
        {
            Assert.True(HarfBuzzVersion.AtLeast(major, minor - 1, micro));
        }
        if (micro != 0)
        {
            Assert.True(HarfBuzzVersion.AtLeast(major, minor, micro - 1));
        }
        Assert.False(HarfBuzzVersion.AtLeast(major + 1, minor, micro));
        Assert.False(HarfBuzzVersion.AtLeast(major, minor + 1, micro));
        Assert.False(HarfBuzzVersion.AtLeast(major, minor, micro + 1));
    }
}
