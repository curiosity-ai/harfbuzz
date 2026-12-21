// Port of test/api/test-var-coords.c.
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class VarCoordsTests
{
    [Fact]
    public void test_get_var_coords()
    {
        var font = new Font(Face("fonts/TestCFF2VF.otf"));

        // Normalized coords as input.
        font.SetVariationCoordsNormalized([100, 0]);
        Assert.True(float.IsNaN(font.VarCoordsDesign[0]));
        Assert.Equal(100, font.VarCoordsNormalized[0]);

        // Design coords as input.
        font.SetVariationCoordsDesign([206f, 0]);
        Assert.Equal(-16117, font.VarCoordsNormalized[0]);
        Assert.Equal(206, (int)font.VarCoordsDesign[0]);
    }

    [Fact]
    public void test_create_without_funcs_var_coords()
    {
        for (int instance = 0; instance < 2; instance++)
        {
            Face face = Face("fonts/Estedad-VF.ttf");
            face.SetIndex(instance << 16);
            var font = new Font(face);

            float[] expected = new float[2];
            int count;
            if (instance != 0)
            {
                OtVar.GetNamedInstanceDesignCoords(face, instance - 1, expected, out count);
            }
            else
            {
                var axes = new OtVarAxisInfo[2];
                OtVar.GetAxisInfos(face, 0, axes, out count);
                for (int i = 0; i < count; i++)
                {
                    expected[i] = axes[i].DefaultValue;
                }
            }
            Assert.Equal(2, count);

            ReadOnlySpan<float> coords = font.VarCoordsDesign;
            Assert.Equal(2, coords.Length);
            for (int i = 0; i < coords.Length; i++)
            {
                Assert.Equal(expected[i], coords[i]);
            }
            Assert.Equal(instance != 0 ? (uint)(instance - 1) : Font.NoVarNamedInstance, font.VarNamedInstance);
        }
    }

    [Fact]
    public void test_get_var_get_axis_infos()
    {
        Face face = Face("fonts/Estedad-VF.ttf");
        Assert.Equal(2, OtVar.GetAxisCount(face));
        var info = new OtVarAxisInfo[1];
        Assert.Equal(2, OtVar.GetAxisInfos(face, 0, info, out int c));
        Assert.Equal(Tag.Create("wght"), info[0].Tag);
        Assert.Equal(1, c);

        OtVar.GetAxisInfos(face, 1, info, out c);
        Assert.Equal(Tag.Create("wdth"), info[0].Tag);
        Assert.Equal(1, c);

        OtVar.GetAxisInfos(face, 2, info, out c);
        Assert.Equal(0, c);
    }
}
