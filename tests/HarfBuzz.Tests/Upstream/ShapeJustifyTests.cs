// Port of test/api/test-shape-justify.c.
using System.Text;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class ShapeJustifyTests
{
    private static Buffer CreateBuffer()
    {
        var buffer = new Buffer();
        buffer.AddUtf8(Encoding.UTF8.GetBytes("\u0627\u0628\u062C")); /* ابج */
        buffer.GuessSegmentProperties();
        return buffer;
    }

    /* Estedad-VF has a wdth axis (100..200, default 100).  At the default
     * instance the text advances 2565 units, at wdth=200 it advances 3565. */
    [Fact]
    public void test_shape_justify_early_returns()
    {
        var font = new Font(ApiFonts.Face("fonts/Estedad-VF.ttf"));
        string[] badShapers = ["nonexistent"];
        Tag wdth = Tag.Create("wdth");

        /* Default advance, computed internally, already inside the target range. */
        float advance = 0f;
        Assert.True(Shaper.ShapeJustify(font, CreateBuffer(), [], [], 2500f, 2600f, ref advance, out Tag varTag, out float varValue));
        Assert.Equal(0u, varTag.Value);
        Assert.Equal(2565f, advance);

        /* Target above the maximum expansion: the axis maximum is returned. */
        advance = 0f;
        Assert.True(Shaper.ShapeJustify(font, CreateBuffer(), [], [], 3600f, 4000f, ref advance, out varTag, out varValue));
        Assert.Equal(wdth, varTag);
        Assert.Equal(200f, varValue);
        Assert.Equal(3565f, advance);

        /* Target below the maximum shrink: the axis minimum is returned. */
        advance = 0f;
        Assert.True(Shaper.ShapeJustify(font, CreateBuffer(), [], [], 2000f, 2100f, ref advance, out varTag, out varValue));
        Assert.Equal(wdth, varTag);
        Assert.Equal(100f, varValue);
        Assert.Equal(2565f, advance);

        /* Shaping failure. */
        advance = 0f;
        Assert.False(Shaper.ShapeJustify(font, CreateBuffer(), [], badShapers, 3000f, 3100f, ref advance, out _, out _));

        /* Solver path. */
        advance = 0f;
        Buffer buffer = CreateBuffer();
        Assert.True(Shaper.ShapeJustify(font, buffer, [], [], 3000f, 3100f, ref advance, out varTag, out varValue));
        Assert.Equal(wdth, varTag);
        Assert.InRange(advance, 3000f, 3100f);
        Assert.InRange(varValue, 100f, 200f);
    }
}
