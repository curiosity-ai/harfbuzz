// Port of test/api/test-subset-avar2.c: differential tests for avar2 partial instancing.
using System.Buffers.Binary;
using HarfBuzz.Subset;

namespace HarfBuzz.Tests.Upstream;

/// <summary>
/// A partial instance of an avar2 font must produce the same final normalized coordinates (fvar normalization +
/// avar v1 + avar v2) as the original font at every retained user-space location.
/// TestAvar2Instance.ttf axes: wght 100/400/900, wdth 50/100/200, GRAD -200/0/150, XOPQ 10/88/160, opsz 8/14/144
/// (and a hidden XTRA driven by wght). avar v1 has interior breakpoints on wght, XOPQ and opsz; the avar2 store
/// drives wght from wdth, and GRAD and XOPQ from wght through one shared delta row; wdth and opsz have no row.
/// </summary>
public sealed class SubsetAvar2Tests
{
    private static readonly Tag Wght = Tag.Create("wght"), Wdth = Tag.Create("wdth"), Grad = Tag.Create("GRAD"), Xopq = Tag.Create("XOPQ"),
        Opsz = Tag.Create("opsz");

    private static Variation V(Tag tag, float value) => new(tag, value);

    /// <summary>Final normalized coords of both faces at one user location, compared by axis tag, in F2Dot14 units.</summary>
    private static void CheckSameCoords(Face orig, Face inst, Variation[] vars, int tolerance)
    {
        Font origFont = new(orig), instFont = new(inst);
        origFont.SetVariations(vars);
        instFont.SetVariations(vars);
        int[] origCoords = origFont.VarCoordsNormalized.ToArray(), instCoords = instFont.VarCoordsNormalized.ToArray();
        OtVarAxisInfo[] origAxes = OtVar.GetAxisInfos(orig), instAxes = OtVar.GetAxisInfos(inst);
        Assert.Equal(6, origCoords.Length); // not vacuous
        Assert.Equal(origAxes.Length, origCoords.Length);
        Assert.Equal(instAxes.Length, instCoords.Length);
        for (int j = 0; j < instAxes.Length; j++)
        {
            int i = Array.FindIndex(origAxes, a => a.Tag == instAxes[j].Tag);
            Assert.True(i >= 0);
            Assert.True(Math.Abs(origCoords[i] - instCoords[j]) <= tolerance,
                $"{instAxes[j].Tag}: {origCoords[i]} vs {instCoords[j]} at {string.Join(",", vars)}");
        }
    }

    /// <summary>Advance and extents of 'A' and the MVAR underline offset at one user location.</summary>
    private static void CheckSameRendering(Face orig, Face inst, Variation[] vars)
    {
        Font origFont = new(orig), instFont = new(inst);
        origFont.SetVariations(vars);
        instFont.SetVariations(vars);
        Assert.True(origFont.TryGetNominalGlyph('A', out uint origGid));
        Assert.True(instFont.TryGetNominalGlyph('A', out uint instGid));
        Assert.True(Math.Abs(origFont.GetGlyphHAdvance(origGid) - instFont.GetGlyphHAdvance(instGid)) <= 1);
        Assert.True(origFont.TryGetGlyphExtents(origGid, out GlyphExtents oe));
        Assert.True(instFont.TryGetGlyphExtents(instGid, out GlyphExtents ie));
        Assert.True(Math.Abs(oe.XBearing - ie.XBearing) <= 1);
        Assert.True(Math.Abs(oe.YBearing - ie.YBearing) <= 1);
        Assert.True(Math.Abs(oe.Width - ie.Width) <= 1);
        Assert.True(Math.Abs(oe.Height - ie.Height) <= 1);
        Assert.True(OtMetricsInfo.TryGetPosition(origFont, MetricsTag.UnderlineOffset, out int ou));
        Assert.True(OtMetricsInfo.TryGetPosition(instFont, MetricsTag.UnderlineOffset, out int iu));
        Assert.True(Math.Abs(ou - iu) <= 1);
    }

    private static Face OpenOriginal()
    {
        Face face = ApiFonts.Face("fonts/TestAvar2Instance.ttf");
        Assert.Equal(6, OtVar.GetAxisCount(face));
        return face;
    }

    private static SubsetInput CreateInput()
    {
        SubsetInput input = new();
        input.KeepEverything();
        return input;
    }

    private static Face Instance(Face face, SubsetInput input, int expectedAxes = 6)
    {
        Face? inst = Subsetter.SubsetFace(face, input);
        Assert.NotNull(inst);
        // All axes are kept (pinned ones as hidden), except self-contained pinned axes.
        Assert.Equal(expectedAxes, OtVar.GetAxisCount(inst));
        return inst;
    }

    private static float Lerp(float lo, float hi, int i, int n) => lo + ((hi - lo) * i / (float)(n - 1));

    /// <summary>A face whose tables come from <paramref name="source"/>, with <paramref name="tag"/> replaced.</summary>
    private static Face WithTable(Face source, string tag, Func<byte[], byte[]> edit)
    {
        Tag t = Tag.Create(tag);
        return Face.CreateForTables(x => x == t ? edit(source.ReferenceTable(x).ToArray()) : source.ReferenceTable(x));
    }

    [Fact]
    public void test_avar2_restrict_same_default()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 200f, 700f, 400f));
        Face inst = Instance(face, input);
        float[] wdths = [50f, 100f, 150f, 200f];
        for (int i = 0; i < 9; i++)
            foreach (float w in wdths)
                CheckSameCoords(face, inst, [V(Wght, Lerp(200f, 700f, i, 9)), V(Wdth, w)], 2);
    }

    [Fact]
    public void test_avar2_restrict_moved_default()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 190f, 900f, 550f));
        Face inst = Instance(face, input);
        float[] wdths = [50f, 100f, 200f];
        float[] kinks = [250f, 400f, 650f];
        for (int i = 0; i < 9 + kinks.Length; i++)
        {
            foreach (float wd in wdths)
            {
                float w = i < 9 ? Lerp(190f, 900f, i, 9) : kinks[i - 9];
                Variation[] vars = [V(Wght, w), V(Wdth, wd)];
                CheckSameCoords(face, inst, vars, 2);
                CheckSameRendering(face, inst, vars);
            }
        }
    }

    [Fact]
    public void test_avar2_restrict_moved_default_positive()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 100f, 500f, 250f));
        Face inst = Instance(face, input);
        float[] wdths = [50f, 100f, 200f];
        for (int i = 0; i < 9; i++)
            foreach (float w in wdths)
                CheckSameCoords(face, inst, [V(Wght, Lerp(100f, 500f, i, 9)), V(Wdth, w)], 2);
    }

    [Fact]
    public void test_avar2_restrict_no_varidx_axis()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wdth, 60f, 200f, 120f));
        Face inst = Instance(face, input);
        float[] wghts = [100f, 400f, 900f];
        for (int i = 0; i < 9; i++)
            foreach (float w in wghts)
                CheckSameCoords(face, inst, [V(Wdth, Lerp(60f, 200f, i, 9)), V(Wght, w)], 2);
    }

    [Fact]
    public void test_avar2_restrict_shared_row()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Xopq, 20f, 160f, 120f));
        Face inst = Instance(face, input);
        float[] grads = [-200f, -50f, 0f, 100f, 150f];
        float[] wghts = [100f, 400f, 900f];
        float[] kinks = [52.9f, 88f];
        for (int i = 0; i < 9 + kinks.Length; i++)
        {
            float x = i < 9 ? Lerp(20f, 160f, i, 9) : kinks[i - 9];
            foreach (float g in grads)
                foreach (float w in wghts)
                    CheckSameCoords(face, inst, [V(Xopq, x), V(Grad, g), V(Wght, w)], 2);
        }
    }

    [Fact]
    public void test_avar2_pin_shared_row()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.PinAxisLocation(face, Xopq, 120f));
        Face inst = Instance(face, input);
        float[] grads = [-200f, -50f, 0f, 100f, 150f];
        float[] wghts = [100f, 400f, 700f, 900f];
        foreach (float g in grads)
            foreach (float w in wghts)
                CheckSameCoords(face, inst, [V(Xopq, 120f), V(Grad, g), V(Wght, w)], 2);
    }

    [Fact]
    public void test_avar2_pin_driven_axis()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.PinAxisLocation(face, Wght, 600f));
        Face inst = Instance(face, input);
        float[] wdths = [50f, 100f, 150f, 200f];
        float[] grads = [0f, 100f];
        foreach (float wd in wdths)
            foreach (float g in grads)
                CheckSameCoords(face, inst, [V(Wght, 600f), V(Wdth, wd), V(Grad, g)], 2);
    }

    [Fact]
    public void test_avar2_pin_at_default()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.PinAxisLocation(face, Xopq, 88f));
        Assert.True(input.PinAxisLocation(face, Wdth, 100f));
        // wdth has no avar2 row: pinning it is self-contained, so it is removed from fvar entirely.
        Face inst = Instance(face, input, 5);
        float[] grads = [-200f, -50f, 0f, 100f, 150f];
        float[] wghts = [100f, 250f, 400f, 650f, 900f];
        foreach (float g in grads)
            foreach (float w in wghts)
                CheckSameCoords(face, inst, [V(Xopq, 88f), V(Wdth, 100f), V(Grad, g), V(Wght, w)], 2);
    }

    [Fact]
    public void test_avar2_restrict_both_shared()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Grad, -100f, 100f, 0f));
        Assert.True(input.SetAxisRange(face, Xopq, 30f, 140f, 88f));
        Face inst = Instance(face, input);
        float[] wghts = [100f, 400f, 900f];
        for (int i = 0; i < 7; i++)
            for (int j = 0; j < 7; j++)
                foreach (float w in wghts)
                    CheckSameCoords(face, inst, [V(Grad, Lerp(-100f, 100f, i, 7)), V(Xopq, Lerp(30f, 140f, j, 7)), V(Wght, w)], 2);
    }

    [Fact]
    public void test_avar2_restrict_steep()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Xopq, 10f, 160f, 140f));
        Face inst = Instance(face, input);
        float[] wghts = [100f, 400f, 900f];
        float[] kinks = [52.9f, 88f];
        for (int i = 0; i < 17 + kinks.Length; i++)
        {
            float x = i < 17 ? Lerp(10f, 160f, i, 17) : kinks[i - 17];
            foreach (float w in wghts)
                CheckSameCoords(face, inst, [V(Xopq, x), V(Wght, w)], 2);
        }
    }

    [Fact]
    public void test_avar2_self_contained_pin()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.PinAxisLocation(face, Opsz, 40f));
        Face inst = Instance(face, input, 5);
        float[] grads = [-200f, 0f, 150f];
        for (int i = 0; i < 9; i++)
        {
            foreach (float g in grads)
            {
                Variation[] vars = [V(Opsz, 40f), V(Wght, Lerp(100f, 900f, i, 9)), V(Grad, g)];
                CheckSameCoords(face, inst, vars, 2);
                CheckSameRendering(face, inst, vars);
            }
        }
    }

    [Fact]
    public void test_avar2_self_contained_plus_range()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.PinAxisLocation(face, Wdth, 150f));
        Assert.True(input.SetAxisRange(face, Wght, 250f, 700f, 400f));
        Face inst = Instance(face, input, 5);
        float[] grads = [-200f, 0f, 150f];
        for (int i = 0; i < 9; i++)
        {
            foreach (float g in grads)
            {
                Variation[] vars = [V(Wdth, 150f), V(Wght, Lerp(250f, 700f, i, 9)), V(Grad, g)];
                CheckSameCoords(face, inst, vars, 2);
                CheckSameRendering(face, inst, vars);
            }
        }
    }

    [Fact]
    public void test_avar2_culling()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 300f, 500f, 400f));
        Face inst = Instance(face, input);
        float[] grads = [-200f, 0f, 150f];
        float[] wdths = [50f, 100f, 200f];
        for (int i = 0; i < 9; i++)
        {
            foreach (float g in grads)
            {
                foreach (float wd in wdths)
                {
                    Variation[] vars = [V(Wght, Lerp(300f, 500f, i, 9)), V(Grad, g), V(Wdth, wd)];
                    CheckSameCoords(face, inst, vars, 2);
                    CheckSameRendering(face, inst, vars);
                }
            }
        }
        // Unreachable gvar/HVAR variations must be gone.
        Assert.True(inst.ReferenceTable(Tag.Create("gvar")).Length < face.ReferenceTable(Tag.Create("gvar")).Length);
        Assert.True(inst.ReferenceTable(Tag.Create("HVAR")).Length < face.ReferenceTable(Tag.Create("HVAR")).Length);
    }

    /// <summary>The avar2 VarIdxMap replaced by the implicit map and the VarStore emptied: implicit indices are out of range.</summary>
    private static byte[] EmptyAvar2Store(byte[] data)
    {
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(data));
        int offset = 8;
        int axisCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6));
        for (int i = 0; i < axisCount; i++) offset += 2 + (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset)) * 4);
        int varStore = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(varStore)));
        Assert.True(BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(varStore + 6)) > 0);
        data.AsSpan(offset, 4).Clear(); // NULL VarIdxMap: implicit map
        data.AsSpan(varStore + 6, 2).Clear(); // VarDataCount = 0
        return data;
    }

    [Fact]
    public void test_avar2_empty_varstore()
    {
        Face face = WithTable(OpenOriginal(), "avar", EmptyAvar2Store);
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 300f, 500f, 400f));
        Face inst = Instance(face, input);
        for (int i = 0; i < 9; i++) CheckSameCoords(face, inst, [V(Wght, Lerp(300f, 500f, i, 9))], 2);
    }

    /// <summary>gvar offsets of glyphs 0 and 2 pointed at glyph 1's data (and glyph 1 at nothing).</summary>
    private static byte[] AliasedGvarData(byte[] data)
    {
        Assert.Equal(3, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(12)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(14)) & 1);
        Assert.True(BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(24)) > BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(22)));
        byte[] start = data[22..24], end = data[24..26];
        start.CopyTo(data, 20);
        end.CopyTo(data, 22);
        start.CopyTo(data, 24);
        end.CopyTo(data, 26);
        return data;
    }

    [Fact]
    public void test_avar2_culling_aliased_gvar_data()
    {
        Face face = WithTable(OpenOriginal(), "gvar", AliasedGvarData);
        SubsetInput input = CreateInput();
        // Keep glyph 0's data in the pass too: with glyph 2 it exceeds the table.
        input.Flags |= SubsetFlags.NotdefOutline;
        Assert.True(input.SetAxisRange(face, Wght, 300f, 500f, 400f));
        Assert.Null(Subsetter.SubsetFace(face, input));
    }

    [Fact]
    public void test_avar2_restrict_steep_no_varidx()
    {
        Face face = OpenOriginal();
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Opsz, 8f, 144f, 120f));
        Face inst = Instance(face, input);
        for (int i = 0; i < 33; i++) CheckSameCoords(face, inst, [V(Opsz, Lerp(8f, 144f, i, 33))], 5);
    }

    /// <summary>avar v2 without VarIdxMap and VarStore, wght with an identity mapping breakpoint every <paramref name="step"/>.</summary>
    private static byte[] Breakpoints(int step)
    {
        int mapCount = (2 * 16384 / step) + 1;
        byte[] data = new byte[8 + (2 + (mapCount * 4)) + (5 * 2) + 8];
        data[1] = 2; // major version
        data[7] = 6; // axisCount
        data[8] = (byte)(mapCount >> 8);
        data[9] = (byte)mapCount;
        for (int i = 0; i < mapCount; i++)
        {
            int p = 10 + (i * 4);
            uint coord = (uint)((i * step) - 16384);
            data[p] = data[p + 2] = (byte)(coord >> 8);
            data[p + 1] = data[p + 3] = (byte)coord;
        }
        return data;
    }

    [Fact]
    public void test_avar2_restrict_many_breakpoints()
    {
        Face source = OpenOriginal();
        foreach (int step in (int[])[64, 1])
        {
            Face face = WithTable(source, "avar", _ => Breakpoints(step));
            SubsetInput input = CreateInput();
            Assert.True(input.SetAxisRange(face, Wght, 200f, 700f, 400f));
            Face inst = Instance(face, input);
            for (int i = 0; i < 9; i++) CheckSameCoords(face, inst, [V(Wght, Lerp(200f, 700f, i, 9))], 2);
        }
    }

    /// <summary>An avar whose axes' delta sets live in a VarData of 65535 rows without regions (rows of no bytes).</summary>
    private static byte[] Avar2EmptyRows()
    {
        const int axisCount = 6, mapCount = 513;
        int tail = 8 + (2 * axisCount) + (4 * mapCount);
        byte[] data = new byte[tail + 8 + 12 + 4 + 6];
        Span<byte> d = data;
        BinaryPrimitives.WriteUInt16BigEndian(d, 2);
        BinaryPrimitives.WriteUInt16BigEndian(d[6..], axisCount);
        BinaryPrimitives.WriteUInt16BigEndian(d[8..], mapCount);
        int p = 10;
        for (int v = -16384; v <= 16384; v += 64, p += 4)
        {
            BinaryPrimitives.WriteUInt16BigEndian(d[p..], (ushort)v);
            BinaryPrimitives.WriteUInt16BigEndian(d[(p + 2)..], (ushort)v);
        }
        Assert.Equal(tail, p + (2 * (axisCount - 1)));
        BinaryPrimitives.WriteUInt16BigEndian(d[(tail + 6)..], (ushort)(tail + 8)); // NULL VarIdxMap; VarStore
        int vs = tail + 8;
        BinaryPrimitives.WriteUInt16BigEndian(d[vs..], 1); // format
        BinaryPrimitives.WriteUInt16BigEndian(d[(vs + 4)..], 12); // VarRegionList
        BinaryPrimitives.WriteUInt16BigEndian(d[(vs + 6)..], 1); // VarDataCount
        BinaryPrimitives.WriteUInt16BigEndian(d[(vs + 10)..], 12 + 4); // VarData
        BinaryPrimitives.WriteUInt16BigEndian(d[(vs + 12)..], axisCount); // no regions
        BinaryPrimitives.WriteUInt16BigEndian(d[(vs + 16)..], 65535); // itemCount; no region indices
        return data;
    }

    [Fact]
    public void test_avar2_empty_rows()
    {
        Face face = WithTable(OpenOriginal(), "avar", _ => Avar2EmptyRows());
        SubsetInput input = CreateInput();
        Assert.True(input.SetAxisRange(face, Wght, 200f, 700f, 400f));
        Assert.Null(Subsetter.SubsetFace(face, input));
    }

    [Fact]
    public void test_avar2_long_delta_overflow()
    {
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];
        byte[] head = new byte[54];
        ((byte[])[0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x5F, 0x0F, 0x3C, 0xF5, 0x00, 0x00, 0x03, 0xE8]).CopyTo(head, 0);
        byte[] fvar =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x10, 0x00, 0x02, 0x00, 0x02, 0x00, 0x14, 0x00, 0x00, 0x00, 0x0C,
            (byte)'w', (byte)'g', (byte)'h', (byte)'t',
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00,
            (byte)'w', (byte)'d', (byte)'t', (byte)'h',
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x01, 0x01,
        ];
        byte[] avar =
        [
            0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x14,
            // ItemVariationStore @ 20
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x1C,
            // VarRegionList @ 32: 2 axes, 1 region: wght=(0,1,1), wdth=(0,0,0)
            0x00, 0x02, 0x00, 0x01, 0x00, 0x00, 0x40, 0x00, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            // VarData @ 48: 2 items, LONG_WORDS|1, 1 region (0)
            0x00, 0x02, 0x80, 0x01, 0x00, 0x01, 0x00, 0x00,
            0x7F, 0xFF, 0xFF, 0xFF, 0x7F, 0xFF, 0xFF, 0xFF,
        ];
        Face builder = Face.CreateBuilder();
        builder.BuilderAddTable(Tag.Create("maxp"), maxp);
        builder.BuilderAddTable(Tag.Create("head"), head);
        builder.BuilderAddTable(Tag.Create("glyf"), new byte[16]);
        builder.BuilderAddTable(Tag.Create("loca"), new byte[6]);
        builder.BuilderAddTable(Tag.Create("fvar"), fvar);
        builder.BuilderAddTable(Tag.Create("avar"), avar);
        Face source = new(builder.ReferenceBlob());

        // Self-contained pin of wght=100 (wdth free): wght must clamp to +1.0, not -1.0.
        {
            SubsetInput input = new();
            input.Glyphs.Add(1);
            Assert.True(input.PinAxisLocation(source, Wght, 100f));
            Face? inst = Subsetter.SubsetFace(source, input);
            Assert.NotNull(inst);
            Font font = new(inst);
            font.SetVariations([V(Wdth, 0f)]);
            Assert.Equal([16384], font.VarCoordsNormalized.ToArray());
        }

        // Partial instancing moving wght's default to 100 while leaving wdth free.
        {
            SubsetInput input = new();
            input.Glyphs.Add(1);
            Assert.True(input.SetAxisRange(source, Wght, 0f, 100f, 100f));
            Face? inst = Subsetter.SubsetFace(source, input);
            Assert.NotNull(inst);
            Font font = new(inst);
            font.SetVariations([V(Wght, 100f), V(Wdth, 0f)]);
            Assert.Equal([16384, 16384], font.VarCoordsNormalized.ToArray());
        }
    }
}
