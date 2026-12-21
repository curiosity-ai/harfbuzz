// Ports of test/api/test-be-glyph-advance.c and test/api/test-be-num-glyphs.c (HarfBuzz builds with
// beyond-64k support unless HB_MINI, so every case runs; the expected values are upstream's for that build).
using System.Globalization;
using System.Text;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class BeyondGlyphCountTests
{
    private static readonly byte[] s_maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x05];

    private static void WriteU16(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }

    private static void WriteU32(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }

    private static void WriteFace(byte[] data, int offset, string tag, uint tableOffset, uint tableLength)
    {
        WriteU32(data, offset, 0x00010000);
        WriteU16(data, offset + 4, 1);
        WriteU32(data, offset + 12, Tag.Create(tag).Value);
        WriteU32(data, offset + 20, tableOffset);
        WriteU32(data, offset + 24, tableLength);
    }

    private static byte[] CreateExtendedTtc(uint major, uint minor, bool malformed)
    {
        int extensionOffset = major == 2 ? 32 : 20;
        int oldFaceOffset = extensionOffset + 8;
        int newFaceOffset = oldFaceOffset + 28;
        int maxpOffset = newFaceOffset + 28;
        int bigMaxpOffset = maxpOffset + 6;
        int length = bigMaxpOffset + 7;
        byte[] data = new byte[length];

        WriteU32(data, 0, Tag.Create("ttcf").Value);
        WriteU16(data, 4, major);
        WriteU16(data, 6, minor);
        WriteU32(data, 8, 2);
        WriteU32(data, 12, (uint)oldFaceOffset);
        WriteU32(data, 16, (uint)oldFaceOffset);

        WriteU32(data, extensionOffset, malformed ? 0xFFFFFFFF : 1);
        WriteU32(data, extensionOffset + 4, (uint)newFaceOffset);

        WriteFace(data, oldFaceOffset, "maxp", (uint)maxpOffset, 6);
        WriteFace(data, newFaceOffset, "MAXP", (uint)bigMaxpOffset, 7);

        WriteU32(data, maxpOffset, 0x00005000);
        WriteU16(data, maxpOffset + 4, 5);
        WriteU32(data, bigMaxpOffset, 0x00005000);
        data[bigMaxpOffset + 4] = 1;
        data[bigMaxpOffset + 6] = 1;
        return data;
    }

    [Fact]
    public void test_maxp_and_loca()
    {
        Face face = Face.CreateBuilder();
        Assert.Equal(0, face.GlyphCount);

        face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tag.Create("maxp"), s_maxp));
        Assert.Equal(5, face.GlyphCount);
    }

    [Fact]
    public void test_extended_ttc()
    {
        for (uint major = 1; major <= 2; major++)
        {
            for (uint minor = 1; minor <= 2; minor++)
            {
                byte[] blob = CreateExtendedTtc(major, minor, malformed: false);
                Assert.Equal(1, Face.Count(blob));
                Assert.Equal(0x10001, new Face(blob, 0).GlyphCount);

                blob = CreateExtendedTtc(major, minor, malformed: true);
                Assert.Equal(0, Face.Count(blob));

                blob = CreateExtendedTtc(major, minor, malformed: false);
                WriteU32(blob, 12, 0xFFFFFFFF);
                WriteU32(blob, 16, 0xFFFFFFFF);
                Assert.Equal(1, Face.Count(blob));
            }
        }
    }

    private static readonly byte[] s_glyfMaxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x01];

    private static byte[] Head(int indexToLocFormat)
    {
        byte[] head = new byte[54];
        WriteU32(head, 0, 0x00010000);
        WriteU32(head, 12, 0x5F0F3CF5);
        WriteU16(head, 18, 1000);
        WriteU16(head, 50, (uint)indexToLocFormat);
        return head;
    }

    private static readonly byte[] s_glyfLoca = [0, 0, 0, 0, 0, 0, 0, 0x15];

    private static readonly byte[] s_glyfData =
    [
        0x00, 0x01, // numberOfContours
        0x00, 0x01, 0x00, 0x02, 0x00, 0x04, 0x00, 0x06, // bounds
        0x00, 0x02, // endPtsOfContours
        0x00, 0x00, // instructionLength
        0x31, 0xB6, 0x96, // flags
        0x0A, 0x0A, // xCoordinates
        0x0A, 0x0A, // yCoordinates
    ];

    private static readonly byte[] s_bigGlyfData =
    [
        0x00, 0x01, // numberOfContours
        0x00, 0x0B, 0x00, 0x0C, 0x00, 0x18, 0x00, 0x1A, // bounds
        0x00, 0x02, // endPtsOfContours
        0x00, 0x00, // instructionLength
        0x31, 0xB6, 0x96, // flags
        0x0A, 0x0A, // xCoordinates
        0x0A, 0x0A, // yCoordinates
    ];

    private static Face CreateGlyfFace(bool addGlyf, bool addLoca)
    {
        Face face = Face.CreateBuilder();
        face.BuilderAddTable(Tag.Create("maxp"), s_glyfMaxp);
        face.BuilderAddTable(Tag.Create("head"), Head(1));
        face.BuilderAddTable(Tag.Create("glyf"), s_glyfData);
        face.BuilderAddTable(Tag.Create("loca"), s_glyfLoca);
        if (addGlyf)
        {
            face.BuilderAddTable(Tag.Create("GLYF"), s_bigGlyfData);
        }
        if (addLoca)
        {
            face.BuilderAddTable(Tag.Create("LOCA"), s_glyfLoca);
        }
        return face;
    }

    /// <summary>Counts like the C test's draw funcs: move_to and cubic_to count; quadratic_to counts separately.</summary>
    private struct CountingSink : IGlyphOutlineSink
    {
        public int Moves, Cubics, Quadratics;

        public void MoveTo(float x, float y) => Moves++;

        public readonly void LineTo(float x, float y)
        {
        }

        public void QuadraticTo(float cx, float cy, float x, float y) => Quadratics++;

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Cubics++;

        public readonly void Close()
        {
        }
    }

    [Fact]
    public void test_GLYF_and_LOCA()
    {
        (bool AddGlyf, bool AddLoca, int Width, int Cubics, int Quadratics)[] cases =
        [
            (false, false, 3, 0, 2),
            (true, false, 3, 0, 2),
            (false, true, 3, 0, 2),
            (true, true, 13, 1, 0),
        ];
        // Both tables contain the cubic flag. Only a complete GLYF/LOCA pair may interpret it as cubic;
        // legacy glyf must still draw quadratics.
        foreach (var c in cases)
        {
            Face face = CreateGlyfFace(c.AddGlyf, c.AddLoca);
            Assert.Equal(1, face.GlyphCount);
            var font = new Font(face);
            Assert.True(font.TryGetGlyphExtents(0, out GlyphExtents extents));
            Assert.Equal(c.Width, extents.Width);
            var sink = new CountingSink();
            font.DrawGlyph(0, ref sink);
            Assert.Equal(c.Cubics, sink.Cubics);
            Assert.Equal(c.Quadratics, sink.Quadratics);
        }
    }

    private readonly struct RecordingSink(StringBuilder sb) : IGlyphOutlineSink
    {
        private static string F(float v) => v.ToString("G6", CultureInfo.InvariantCulture);

        public void MoveTo(float x, float y) => sb.Append(CultureInfo.InvariantCulture, $"M{F(x)},{F(y)};");

        public void LineTo(float x, float y)
        {
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
            sb.Append(CultureInfo.InvariantCulture, $"C{F(c1x)},{F(c1y)},{F(c2x)},{F(c2y)},{F(x)},{F(y)};");

        public void Close() => sb.Append("Z;");
    }

    [Fact]
    public void test_GLYF_cubic_contours()
    {
        byte[] allOff = [0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x64, 0x00, 0x03, 0x00, 0x00, 0xB0, 0xB2, 0xB4, 0xA2, 0x64, 0x64, 0x64];
        byte[] twoContours =
        [
            0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x2C, 0x00, 0x64, 0x00, 0x03, 0x00, 0x07, 0x00, 0x00, 0xB0, 0xB2, 0xB4, 0xA2,
            0x96, 0xB2, 0xB4, 0xA2, 0x64, 0x64, 0xC8, 0x64, 0x64, 0x64, 0x64, 0x64,
        ];
        byte[] twoControls = [0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x64, 0x00, 0x01, 0x00, 0x00, 0xB0, 0xB6, 0x64, 0x64];
        (byte[] Data, uint Points, uint Contours, uint Width, string Path)[] cases =
        [
            (allOff, 4, 1, 100, "M100,50;C100,100,0,100,0,50;C0,0,100,0,100,50;Z;"),
            (twoContours, 8, 2, 300,
                "M100,50;C100,100,0,100,0,50;C0,0,100,0,100,50;Z;M300,50;C300,100,200,100,200,50;C200,0,300,0,300,50;Z;"),
            (twoControls, 2, 1, 100, "M50,50;C0,0,100,100,50,50;Z;"),
        ];
        foreach (var c in cases)
        {
            // Current OFF uppercase companion tables.
            byte[] maxp = new byte[33], head = new byte[54], hhea = new byte[38], hmtx = new byte[4], loca = new byte[8];
            WriteU32(maxp, 0, 0x00010000);
            maxp[6] = 1; // numGlyphs: uint24
            WriteU16(maxp, 7, c.Points);
            WriteU16(maxp, 9, c.Contours);
            WriteU16(maxp, 15, 2); // maxZones
            WriteU32(head, 0, 0x00010000);
            WriteU32(head, 12, 0x5F0F3CF5);
            WriteU16(head, 18, 1000);
            WriteU16(head, 40, c.Width);
            WriteU16(head, 42, 100);
            WriteU16(head, 50, 1); // long LOCA offsets
            WriteU32(hhea, 0, 0x00010000);
            WriteU16(hhea, 4, 800);
            WriteU16(hhea, 6, unchecked((uint)-200));
            WriteU16(hhea, 10, 600);
            WriteU16(hhea, 14, 600 - c.Width);
            WriteU16(hhea, 16, c.Width);
            WriteU16(hhea, 18, 1);
            WriteU32(hhea, 34, 1); // numberOfHMetrics: uint32
            WriteU16(hmtx, 0, 600);
            WriteU32(loca, 4, (uint)c.Data.Length);

            Face face = Face.CreateBuilder();
            face.BuilderAddTable(Tag.Create("MAXP"), maxp);
            face.BuilderAddTable(Tag.Create("head"), head);
            face.BuilderAddTable(Tag.Create("HHEA"), hhea);
            face.BuilderAddTable(Tag.Create("HMTX"), hmtx);
            face.BuilderAddTable(Tag.Create("LOCA"), loca);
            face.BuilderAddTable(Tag.Create("GLYF"), c.Data);
            Assert.Equal(1, face.GlyphCount);
            var font = new Font(face);
            var path = new StringBuilder();
            var sink = new RecordingSink(path);
            font.DrawGlyph(0, ref sink);
            Assert.Equal(c.Path, path.ToString());
        }
    }

    private static Face CreateCompositeFace(bool extended)
    {
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];
        byte[] loca = [0, 0, 0, 0, 0, 0, 0, 0x11, 0, 0, 0, 0x26];
        byte[] glyf =
        [
            0xFF, 0xFF, // numberOfContours
            0x00, 0x00, 0x00, 0x00, 0x00, 0x14, 0x00, 0x14, // bounds
            0x20, 0x02, // GID_IS_24BIT | ARGS_ARE_XY_VALUES
            0x00, 0x00, 0x01, // glyphIndex
            0x00, 0x00, // arguments
            0x00, 0x01, // numberOfContours
            0x00, 0x00, 0x00, 0x00, 0x00, 0x14, 0x00, 0x14, // bounds
            0x00, 0x02, // endPtsOfContours
            0x00, 0x00, // instructionLength
            0x31, 0xB6, 0x96, // flags
            0x0A, 0x0A, // xCoordinates
            0x0A, 0x0A, // yCoordinates
        ];
        Face face = Face.CreateBuilder();
        face.BuilderAddTable(Tag.Create("maxp"), maxp);
        face.BuilderAddTable(Tag.Create("head"), Head(1));
        face.BuilderAddTable(Tag.Create("glyf"), glyf);
        face.BuilderAddTable(Tag.Create("loca"), loca);
        if (extended)
        {
            face.BuilderAddTable(Tag.Create("GLYF"), glyf);
            face.BuilderAddTable(Tag.Create("LOCA"), loca);
        }
        return face;
    }

    [Fact]
    public void test_GLYF_composite_gid()
    {
        var font = new Font(CreateCompositeFace(extended: true));
        var sink = new CountingSink();
        font.DrawGlyph(0, ref sink);
        Assert.True(sink.Moves > 0);

        font = new Font(CreateCompositeFace(extended: false));
        sink = new CountingSink();
        font.DrawGlyph(0, ref sink);
        Assert.Equal(0, sink.Moves);
    }

    [Fact]
    public void test_maxp_and_hmtx()
    {
        byte[] loca = new byte[18];
        byte[] hhea = new byte[36];
        hhea[1] = 1; // version 1.0
        hhea[4] = 0x02; // ascender 0x200
        hhea[7] = 0x10; // descender 0x10
        hhea[16] = 0x01; // maxExtent 0x100
        hhea[35] = 0x02; // numberOfLongMetrics
        byte[] hmtx = [0, 1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0, 7, 0, 8, 0, 9, 0];
        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tag.Create("maxp"), s_maxp));
        Assert.True(face.BuilderAddTable(Tag.Create("loca"), loca));
        Assert.True(face.BuilderAddTable(Tag.Create("hhea"), hhea));
        Assert.True(face.BuilderAddTable(Tag.Create("hmtx"), hmtx));
        var font = new Font(face);
        Assert.Equal(1, font.GetGlyphHAdvance(0));
        Assert.Equal(3, font.GetGlyphHAdvance(1));
        Assert.Equal(3, font.GetGlyphHAdvance(2));
        Assert.Equal(3, font.GetGlyphHAdvance(3));
        Assert.Equal(3, font.GetGlyphHAdvance(4));
        Assert.Equal(0, font.GetGlyphHAdvance(8));
        Assert.Equal(0, font.GetGlyphHAdvance(9));
        Assert.Equal(0, font.GetGlyphHAdvance(10));
        Assert.Equal(0, font.GetGlyphHAdvance(11));
    }
}
