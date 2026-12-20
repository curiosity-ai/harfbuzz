using System.Buffers.Binary;
using HarfBuzz.Raster;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>Port of HarfBuzz's <c>test/vector/test-vector-budget.c</c>.</summary>
public sealed class VectorBudgetTests
{
    public static TheoryData<VectorFormat> Formats => new() { VectorFormat.Svg, VectorFormat.Pdf };

    [Theory]
    [MemberData(nameof(Formats))]
    public void Budgets(VectorFormat format)
    {
        Font font = VectorTestUtil.OpenFont("glyphs.ttf");
        VectorDraw draw = VectorDraw.CreateOrFail(format)!;
        VectorPaint paint = VectorPaint.CreateOrFail(format)!;

        Assert.Equal(RasterBudget.Default, draw.Budget);
        Assert.InRange(draw.BudgetRemaining, 1, RasterBudget.Unlimited - 1);
        Assert.Equal(RasterBudget.Default, paint.Budget);
        Assert.InRange(paint.BudgetRemaining, 1, RasterBudget.Unlimited - 1);

        Assert.True(draw.SetBudget(1));
        draw.DrawGlyph(font, 0, VectorExtentsMode.None);
        Assert.True(draw.BudgetRemaining < 0);
        draw.Clear();
        Assert.Equal(1, draw.Budget);
        Assert.Equal(1, draw.BudgetRemaining);
        draw.Reset();
        Assert.Equal(RasterBudget.Default, draw.Budget);
        Assert.True(draw.BudgetRemaining > 0);

        Assert.True(paint.SetBudget(1));
        paint.PaintGlyph(font, 0, VectorExtentsMode.None);
        Assert.True(paint.BudgetRemaining < 0);
        paint.Clear();
        Assert.Equal(1, paint.Budget);
        Assert.Equal(1, paint.BudgetRemaining);
        paint.Reset();
        Assert.Equal(RasterBudget.Default, paint.Budget);
        Assert.True(paint.BudgetRemaining > 0);

        Assert.True(draw.SetBudget(RasterBudget.Unlimited));
        Assert.Equal(RasterBudget.Unlimited, draw.Budget);
        Assert.Equal(RasterBudget.Unlimited, draw.BudgetRemaining);
        Assert.True(paint.SetBudget(RasterBudget.Unlimited));
        Assert.Equal(RasterBudget.Unlimited, paint.Budget);
        Assert.Equal(RasterBudget.Unlimited, paint.BudgetRemaining);
    }

    [Fact]
    public void DocumentCap()
    {
        VectorPaint paint = VectorPaint.CreateOrFail(VectorFormat.Svg)!;
        byte[] data = new byte[48 << 20];
        var ext = new GlyphExtents(0, 100, 100, -100);
        paint.SetGlyphExtents(ext);
        paint.Image(data, 100, 100, PaintImageFormat.Png, 0f, ext);
        byte[]? output = paint.Render();
        Assert.True(output is null || output.Length <= 40 << 20);

        paint.Clear();
        paint.SetGlyphExtents(ext);
        paint.Image(new byte[12], 4, 3, PaintImageFormat.Png, 0f, ext);
        Assert.NotNull(paint.Render());
    }

    /// <summary>LSB-first bit writer, enough to hand-roll a zlib stream.</summary>
    private sealed class BitWriter
    {
        public readonly List<byte> Data = [];
        private uint _bits;
        private int _nbits;

        public void PutBits(uint value, int n)
        {
            _bits |= value << _nbits;
            _nbits += n;
            while (_nbits >= 8)
            {
                Data.Add((byte)_bits);
                _bits >>= 8;
                _nbits -= 8;
            }
        }

        public void PutCode(uint code, int n)
        {
            uint rev = 0;
            for (int i = 0; i < n; i++)
            {
                rev |= ((code >> i) & 1u) << (n - 1 - i);
            }
            PutBits(rev, n);
        }

        public int PendingBits => _nbits;
    }

    /// <summary>zlib-wraps <paramref name="n"/> zero bytes as one fixed-Huffman deflate block.</summary>
    private static byte[] ZlibZeros(uint n)
    {
        var w = new BitWriter();
        w.PutBits(0x78, 8);
        w.PutBits(0x01, 8);
        w.PutBits(1, 1);
        w.PutBits(1, 2);
        uint done = 0;
        if (done < n)
        {
            w.PutCode(0x30, 8);
            done++;
        }
        for (; n - done >= 258; done += 258)
        {
            w.PutCode(0xC5, 8);
            w.PutCode(0, 5);
        }
        for (; done < n; done++)
        {
            w.PutCode(0x30, 8);
        }
        w.PutCode(0, 7);
        w.PutBits(0, (8 - w.PendingBits) % 8);
        uint adler = ((n % 65521u) << 16) | 1u;
        for (int i = 3; i >= 0; i--)
        {
            w.PutBits((adler >> (8 * i)) & 0xFF, 8);
        }
        return [.. w.Data];
    }

    private static void PngChunk(List<byte> png, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        png.AddRange(len);
        png.AddRange(System.Text.Encoding.ASCII.GetBytes(type));
        png.AddRange(data);
        png.AddRange(new byte[4]);
    }

    [Fact]
    public void IndexedSmaskCap()
    {
        const uint Width = 8193, Height = 5120;
        byte[] idat = ZlibZeros((Width + 1) * Height);
        var png = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, Width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), Height);
        ihdr[8] = 8;
        ihdr[9] = 3;
        PngChunk(png, "IHDR", ihdr);
        PngChunk(png, "PLTE", [0, 0, 0]);
        PngChunk(png, "tRNS", [0]);
        PngChunk(png, "IDAT", idat);
        PngChunk(png, "IEND", []);

        VectorPaint paint = VectorPaint.CreateOrFail(VectorFormat.Pdf)!;
        var ext = new GlyphExtents(0, 100, 100, -100);
        paint.SetGlyphExtents(ext);
        paint.Image(png.ToArray(), Width, Height, PaintImageFormat.Png, 0f, ext);
        byte[]? output = paint.Render();
        Assert.NotNull(output);
        Assert.True(output.Length > png.Count);
        Assert.DoesNotContain("/SMask", VectorTestUtil.Doc(output), StringComparison.Ordinal);
    }

    private static void Put(byte[] b, int at, int size, uint value)
    {
        while (size-- > 0)
        {
            b[at + size] = (byte)(value & 255);
            value >>= 8;
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void NestedColorGlyphs(VectorFormat format)
    {
        const int Levels = 30, FanOut = 3;
        const int BaseGlyphList = 34;
        const int ColrLayers = 4 + ((Levels + 1) * 6);
        const int LayerList = BaseGlyphList + ColrLayers + ((Levels + 1) * 6);
        const int ColrGlyphs = 4 + (Levels * FanOut * 4);
        const int Size = LayerList + ColrGlyphs + (Levels * 3);
        byte[] colr = new byte[Size];
        Put(colr, 0, 2, 1);
        Put(colr, 14, 4, BaseGlyphList);
        Put(colr, 18, 4, LayerList);
        Put(colr, BaseGlyphList, 4, Levels + 1);
        Put(colr, LayerList, 4, Levels * FanOut);
        for (uint i = 0; i <= Levels; i++)
        {
            Put(colr, BaseGlyphList + 4 + (int)(i * 6), 2, i);
            Put(colr, BaseGlyphList + 4 + (int)(i * 6) + 2, 4, ColrLayers + (i * 6));
            Put(colr, BaseGlyphList + ColrLayers + (int)(i * 6), 1, 1);
            if (i == Levels)
            {
                break;
            }
            Put(colr, BaseGlyphList + ColrLayers + (int)(i * 6) + 1, 1, FanOut);
            Put(colr, BaseGlyphList + ColrLayers + (int)(i * 6) + 2, 4, i * FanOut);
            for (uint j = 0; j < FanOut; j++)
            {
                Put(colr, LayerList + 4 + (int)(((i * FanOut) + j) * 4), 4, ColrGlyphs + (i * 3));
            }
            Put(colr, LayerList + ColrGlyphs + (int)(i * 3), 1, 11);
            Put(colr, LayerList + ColrGlyphs + (int)(i * 3) + 1, 2, i + 1);
        }
        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp, 0x00005000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), Levels + 1);
        var font = new Font(new Face(Sfnt(("COLR", colr), ("maxp", maxp))));
        Assert.True(VectorPaint.CreateOrFail(format)!.PaintGlyphOrFail(font, 0, VectorExtentsMode.None));
    }

    /// <summary>An sfnt with the tables in the order given (no checksums).</summary>
    private static byte[] Sfnt(params (string Tag, byte[] Data)[] tables)
    {
        var dir = new List<byte>();
        var data = new List<byte>();
        Span<byte> b = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(b, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(b[4..], (ushort)tables.Length);
        b[6..12].Clear();
        dir.AddRange(b[..12]);
        int offset = 12 + (tables.Length * 16);
        foreach ((string tag, byte[] bytes) in tables)
        {
            BinaryPrimitives.WriteUInt32BigEndian(b, Tag.Create(tag).Value);
            BinaryPrimitives.WriteUInt32BigEndian(b[4..], 0);
            BinaryPrimitives.WriteUInt32BigEndian(b[8..], (uint)(offset + data.Count));
            BinaryPrimitives.WriteUInt32BigEndian(b[12..], (uint)bytes.Length);
            dir.AddRange(b);
            data.AddRange(bytes);
            while (data.Count % 4 != 0)
            {
                data.Add(0);
            }
        }
        return [.. dir, .. data];
    }

    [Fact]
    public void PdfObjectsCap()
    {
        var stops = new ColorStop[1000];
        for (int i = 0; i < stops.Length; i++)
        {
            stops[i] = new ColorStop(i / 999f, false, Color.FromBgra((byte)(i & 0xFF), 0, 0, 255));
        }
        VectorPaint paint = VectorPaint.CreateOrFail(VectorFormat.Pdf)!;
        paint.SetGlyphExtents(new GlyphExtents(0, 100, 100, -100));
        for (int i = 0; i < 500; i++)
        {
            paint.LinearGradient(new ColorLine(stops, PaintExtend.Pad), 0, 0, 100, 0, 0, 100);
        }
        Assert.Null(paint.Render());
    }
}
