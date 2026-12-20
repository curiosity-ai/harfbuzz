// The PNG reading and writing that hb-raster-image.cc does through libpng, in managed code: a
// decoder that applies the transforms hb_raster_image_t::deserialize_from_png asks libpng for
// (png_set_strip_16, palette_to_rgb, expand_gray_1_2_4_to_8, tRNS_to_alpha, gray_to_rgb,
// add_alpha filler 0xff, interlace handling) to give 8-bit RGBA rows, failing where libpng errors
// out (bad signature or IHDR, CRC of a critical chunk, a missing PLTE, an unknown critical chunk, a
// bad filter type, too little image data, data cut short before IEND); and an encoder for 8-bit
// RGBA. Inflate and deflate are System.IO.Compression's, so encoded files are not byte-identical
// to libpng's (their pixels are).
using System.Buffers.Binary;
using System.IO.Compression;

namespace HarfBuzz.Raster;

internal static class PngCodec
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>libpng's default <c>PNG_USER_WIDTH_MAX</c> / <c>PNG_USER_HEIGHT_MAX</c>.</summary>
    private const uint UserDimensionMax = 1000000;

    private static readonly uint[] s_crcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            t[n] = c;
        }
        return t;
    }

    private static uint Crc(ReadOnlySpan<byte> data, uint crc = 0xFFFFFFFFu)
    {
        foreach (byte b in data)
        {
            crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    /// <summary>
    /// Decodes <paramref name="png"/> to 8-bit RGBA rows, top to bottom; false where libpng would fail
    /// or the image is wider or taller than <paramref name="maxDimension"/>.
    /// </summary>
    public static bool TryDecodeRgba(ReadOnlySpan<byte> png, uint maxDimension, out byte[] rgba, out uint width, out uint height)
    {
        rgba = [];
        width = height = 0;
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature))
        {
            return false;
        }
        int pos = 8;
        bool haveIhdr = false, sawIdat = false, sawIend = false;
        uint w = 0, h = 0;
        int bitDepth = 0, colorType = 0, interlace = 0;
        ReadOnlySpan<byte> plte = default;
        bool havePlte = false;
        ReadOnlySpan<byte> trns = default;
        bool haveTrns = false;
        var idat = new MemoryStream();
        while (!sawIend)
        {
            if (png.Length - pos < 12)
            {
                return false; // libpng's read callback runs out of data: png_error.
            }
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png[pos..]);
            if (len > 0x7FFFFFFF || len > (uint)(png.Length - pos - 12))
            {
                return false;
            }
            ReadOnlySpan<byte> typeBytes = png.Slice(pos + 4, 4);
            ReadOnlySpan<byte> data = png.Slice(pos + 8, (int)len);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(png[(pos + 8 + (int)len)..]);
            pos += 12 + (int)len;
            foreach (byte c in typeBytes)
            {
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                {
                    return false; // "invalid chunk type"
                }
            }
            bool critical = (typeBytes[0] & 0x20) == 0;
            bool crcOk = (Crc(data, Crc(typeBytes)) ^ 0xFFFFFFFFu) == crc;
            if (!crcOk)
            {
                if (critical)
                {
                    return false;
                }
                continue; // Ancillary: discarded with a warning.
            }
            uint type = BinaryPrimitives.ReadUInt32BigEndian(typeBytes);
            if (!haveIhdr && type != 0x49484452u)
            {
                return false; // "missing IHDR"
            }
            switch (type)
            {
                case 0x49484452u: // IHDR
                    if (haveIhdr || len != 13)
                    {
                        return false;
                    }
                    haveIhdr = true;
                    w = BinaryPrimitives.ReadUInt32BigEndian(data);
                    h = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    bitDepth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                    if (w == 0 || h == 0 || w > 0x7FFFFFFF || h > 0x7FFFFFFF || data[10] != 0 || data[11] != 0 || interlace > 1)
                    {
                        return false;
                    }
                    if (w > UserDimensionMax || h > UserDimensionMax)
                    {
                        return false;
                    }
                    bool depthOk = colorType switch
                    {
                        0 => bitDepth is 1 or 2 or 4 or 8 or 16,
                        3 => bitDepth is 1 or 2 or 4 or 8,
                        2 or 4 or 6 => bitDepth is 8 or 16,
                        _ => false,
                    };
                    if (!depthOk)
                    {
                        return false;
                    }
                    break;
                case 0x504C5445u: // PLTE
                    if (havePlte || sawIdat)
                    {
                        if (critical && sawIdat)
                        {
                            return false;
                        }
                        break;
                    }
                    if (colorType is 0 or 4)
                    {
                        return false; // "invalid" PLTE for gray: png_chunk_error.
                    }
                    if (len % 3 != 0 || len == 0 || len / 3 > (colorType == 3 ? 1u << bitDepth : 256u))
                    {
                        if (colorType == 3)
                        {
                            return false;
                        }
                        break; // Benign for truecolor.
                    }
                    plte = data;
                    havePlte = true;
                    break;
                case 0x74524E53u: // tRNS
                    if (sawIdat || haveTrns)
                    {
                        break;
                    }
                    if (colorType == 3)
                    {
                        if (!havePlte || len == 0 || len > (uint)(plte.Length / 3))
                        {
                            break;
                        }
                    }
                    else if (colorType == 0)
                    {
                        if (len != 2)
                        {
                            break;
                        }
                    }
                    else if (colorType == 2)
                    {
                        if (len != 6)
                        {
                            break;
                        }
                    }
                    else
                    {
                        break; // tRNS with an alpha channel: invalid, ignored.
                    }
                    trns = data;
                    haveTrns = true;
                    break;
                case 0x49444154u: // IDAT
                    if (colorType == 3 && !havePlte)
                    {
                        return false; // "Missing PLTE before IDAT"
                    }
                    sawIdat = true;
                    idat.Write(data);
                    break;
                case 0x49454E44u: // IEND
                    sawIend = true;
                    break;
                default:
                    if (critical)
                    {
                        return false; // "unknown critical chunk"
                    }
                    break;
            }
        }
        if (!sawIdat || w > maxDimension || h > maxDimension)
        {
            return false;
        }

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            _ => 4,
        };
        int bitsPerPixel = channels * bitDepth;
        int bpp = Math.Max(1, bitsPerPixel / 8); // filter byte distance

        // Rows of each pass (one pass unless interlaced), unfiltered into the raw image, MSB-first packing.
        long rawRowBytes = ((long)w * bitsPerPixel + 7) / 8;
        long rawSize = rawRowBytes * h;
        if (rawSize > int.MaxValue / 2)
        {
            return false;
        }
        byte[] raw = new byte[rawSize];
        idat.Position = 0;
        try
        {
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            if (interlace == 0)
            {
                if (!ReadPass(z, raw, (int)rawRowBytes, (int)h, bpp, (dst, row, rowData) => rowData.CopyTo(dst.AsSpan(row * (int)rawRowBytes))))
                {
                    return false;
                }
            }
            else
            {
                ReadOnlySpan<int> xs = [0, 4, 0, 2, 0, 1, 0];
                ReadOnlySpan<int> ys = [0, 0, 4, 0, 2, 0, 1];
                ReadOnlySpan<int> dxs = [8, 8, 4, 4, 2, 2, 1];
                ReadOnlySpan<int> dys = [8, 8, 8, 4, 4, 2, 2];
                for (int p = 0; p < 7; p++)
                {
                    int x0 = xs[p], y0 = ys[p], dx = dxs[p], dy = dys[p];
                    long pw = w > (uint)x0 ? ((w - (uint)x0) + (uint)dx - 1) / (uint)dx : 0;
                    long ph = h > (uint)y0 ? ((h - (uint)y0) + (uint)dy - 1) / (uint)dy : 0;
                    if (pw == 0 || ph == 0)
                    {
                        continue;
                    }
                    int passRowBytes = (int)((pw * bitsPerPixel + 7) / 8);
                    if (!ReadPass(z, raw, passRowBytes, (int)ph, bpp, (dst, row, rowData) =>
                        {
                            int y = y0 + (row * dy);
                            for (int i = 0; i < pw; i++)
                            {
                                int x = x0 + (i * dx);
                                CopyPixel(rowData, i, dst, (y * rawRowBytes), x, bitsPerPixel);
                            }
                        }))
                    {
                        return false;
                    }
                }
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }

        // Transforms to 8-bit RGBA.
        rgba = new byte[(long)w * h * 4];
        Span<byte> pal = stackalloc byte[256 * 3];
        pal.Clear();
        plte.CopyTo(pal);
        Span<byte> palAlpha = stackalloc byte[256];
        palAlpha.Fill(0xFF);
        int numTrans = 0;
        int trnsGray = -1, trnsR = -1, trnsG = -1, trnsB = -1;
        if (haveTrns)
        {
            if (colorType == 3)
            {
                trns.CopyTo(palAlpha);
                numTrans = trns.Length;
            }
            else if (colorType == 0)
            {
                trnsGray = BinaryPrimitives.ReadUInt16BigEndian(trns) & ((1 << bitDepth) - 1);
            }
            else
            {
                int mask = bitDepth == 16 ? 0xFFFF : 0xFF;
                trnsR = BinaryPrimitives.ReadUInt16BigEndian(trns) & mask;
                trnsG = BinaryPrimitives.ReadUInt16BigEndian(trns[2..]) & mask;
                trnsB = BinaryPrimitives.ReadUInt16BigEndian(trns[4..]) & mask;
            }
        }
        _ = numTrans;
        for (int y = 0; y < h; y++)
        {
            ReadOnlySpan<byte> src = raw.AsSpan((int)(y * rawRowBytes), (int)rawRowBytes);
            Span<byte> dst = rgba.AsSpan((int)((long)y * w * 4), (int)(w * 4));
            for (int x = 0; x < w; x++)
            {
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0:
                    {
                        int v = Sample(src, x, bitDepth);
                        if (v == trnsGray)
                        {
                            a = 0;
                        }
                        byte s = bitDepth switch
                        {
                            1 => (byte)(v * 0xFF),
                            2 => (byte)(v * 0x55),
                            4 => (byte)(v * 0x11),
                            8 => (byte)v,
                            _ => (byte)(v >> 8),
                        };
                        r = g = b = s;
                        break;
                    }
                    case 3:
                    {
                        int i = Sample(src, x, bitDepth);
                        r = pal[i * 3];
                        g = pal[(i * 3) + 1];
                        b = pal[(i * 3) + 2];
                        a = palAlpha[i];
                        break;
                    }
                    case 2:
                    {
                        int rr = Sample(src, x * 3, bitDepth), gg = Sample(src, (x * 3) + 1, bitDepth), bb = Sample(src, (x * 3) + 2, bitDepth);
                        if (rr == trnsR && gg == trnsG && bb == trnsB)
                        {
                            a = 0;
                        }
                        int shift = bitDepth == 16 ? 8 : 0;
                        r = (byte)(rr >> shift);
                        g = (byte)(gg >> shift);
                        b = (byte)(bb >> shift);
                        break;
                    }
                    case 4:
                    {
                        int shift = bitDepth == 16 ? 8 : 0;
                        r = g = b = (byte)(Sample(src, x * 2, bitDepth) >> shift);
                        a = (byte)(Sample(src, (x * 2) + 1, bitDepth) >> shift);
                        break;
                    }
                    default:
                    {
                        int shift = bitDepth == 16 ? 8 : 0;
                        r = (byte)(Sample(src, x * 4, bitDepth) >> shift);
                        g = (byte)(Sample(src, (x * 4) + 1, bitDepth) >> shift);
                        b = (byte)(Sample(src, (x * 4) + 2, bitDepth) >> shift);
                        a = (byte)(Sample(src, (x * 4) + 3, bitDepth) >> shift);
                        break;
                    }
                }
                dst[x * 4] = r;
                dst[(x * 4) + 1] = g;
                dst[(x * 4) + 2] = b;
                dst[(x * 4) + 3] = a;
            }
        }
        width = w;
        height = h;
        return true;
    }

    /// <summary>The <paramref name="index"/>th sample of a row of <paramref name="bits"/>-bit samples.</summary>
    private static int Sample(ReadOnlySpan<byte> row, int index, int bits)
    {
        switch (bits)
        {
            case 8:
                return row[index];
            case 16:
                return (row[index * 2] << 8) | row[(index * 2) + 1];
            default:
            {
                int bit = index * bits;
                return (row[bit >> 3] >> (8 - bits - (bit & 7))) & ((1 << bits) - 1);
            }
        }
    }

    private static void CopyPixel(ReadOnlySpan<byte> srcRow, int srcIndex, byte[] dst, long dstRowStart, int dstIndex, int bitsPerPixel)
    {
        if (bitsPerPixel >= 8)
        {
            int n = bitsPerPixel / 8;
            srcRow.Slice(srcIndex * n, n).CopyTo(dst.AsSpan((int)(dstRowStart + (dstIndex * n)), n));
            return;
        }
        int sbit = srcIndex * bitsPerPixel;
        int v = (srcRow[sbit >> 3] >> (8 - bitsPerPixel - (sbit & 7))) & ((1 << bitsPerPixel) - 1);
        int dbit = dstIndex * bitsPerPixel;
        int shift = 8 - bitsPerPixel - (dbit & 7);
        int di = (int)(dstRowStart + (dbit >> 3));
        dst[di] = (byte)((dst[di] & ~(((1 << bitsPerPixel) - 1) << shift)) | (v << shift));
    }

    private delegate void RowSink(byte[] dst, int row, ReadOnlySpan<byte> rowData);

    private static bool ReadPass(Stream z, byte[] dst, int rowBytes, int rows, int bpp, RowSink sink)
    {
        byte[] prev = new byte[rowBytes];
        byte[] cur = new byte[rowBytes + 1];
        for (int y = 0; y < rows; y++)
        {
            if (!ReadFully(z, cur))
            {
                return false; // "Not enough image data"
            }
            byte filter = cur[0];
            Span<byte> row = cur.AsSpan(1);
            switch (filter)
            {
                case 0:
                    break;
                case 1:
                    for (int i = bpp; i < rowBytes; i++)
                    {
                        row[i] += row[i - bpp];
                    }
                    break;
                case 2:
                    for (int i = 0; i < rowBytes; i++)
                    {
                        row[i] += prev[i];
                    }
                    break;
                case 3:
                    for (int i = 0; i < rowBytes; i++)
                    {
                        int a = i >= bpp ? row[i - bpp] : 0;
                        row[i] += (byte)((a + prev[i]) >> 1);
                    }
                    break;
                case 4:
                    for (int i = 0; i < rowBytes; i++)
                    {
                        int a = i >= bpp ? row[i - bpp] : 0;
                        int b = prev[i];
                        int c = i >= bpp ? prev[i - bpp] : 0;
                        int p = a + b - c;
                        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                        row[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                    }
                    break;
                default:
                    return false; // "bad adaptive filter value"
            }
            sink(dst, y, row);
            row.CopyTo(prev);
        }
        return true;
    }

    private static bool ReadFully(Stream s, Span<byte> buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = s.Read(buffer[read..]);
            if (n <= 0)
            {
                return false;
            }
            read += n;
        }
        return true;
    }

    /// <summary>Encodes 8-bit RGBA rows, top to bottom, as a noninterlaced PNG.</summary>
    public static byte[] EncodeRgba(ReadOnlySpan<byte> rgba, uint width, uint height)
    {
        var output = new MemoryStream();
        output.Write(Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[4..], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = ihdr[11] = ihdr[12] = 0;
        WriteChunk(output, 0x49484452u, ihdr);

        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            int rowBytes = (int)width * 4;
            byte[] row = new byte[rowBytes + 1];
            for (int y = 0; y < height; y++)
            {
                row[0] = 0;
                rgba.Slice(y * rowBytes, rowBytes).CopyTo(row.AsSpan(1));
                z.Write(row);
            }
        }
        WriteChunk(output, 0x49444154u, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, 0x49454E44u, default);
        return output.ToArray();
    }

    private static void WriteChunk(Stream s, uint type, ReadOnlySpan<byte> data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(head[4..], type);
        s.Write(head);
        s.Write(data);
        uint crc = Crc(data, Crc(head[4..])) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        s.Write(tail);
    }
}
