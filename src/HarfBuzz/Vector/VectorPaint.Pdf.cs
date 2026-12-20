// Port of hb-vector-paint-pdf.cc and hb-vector-paint-pdf-image.hh: the PDF paint funcs and
// document of hb_vector_paint_t (shadings for gradients, Coons-patch meshes for sweeps, isolated
// transparency groups as Form XObjects, soft masks for the Porter-Duff modes, PNG images as image
// XObjects with soft masks for their alpha).
using System.Buffers.Binary;
using System.IO.Compression;

namespace HarfBuzz.Vector;

/// <summary><c>hb_pdf_resources_t</c>: the extra objects of a PDF paint session.</summary>
internal sealed class PdfResources
{
    public readonly List<VectorBuffer> Objects = [];
    public readonly VectorBuffer ExtgstateDict = new();
    public readonly VectorBuffer ShadingDict = new();
    public readonly VectorBuffer XobjectDict = new();
    public uint ExtgstateCount;
    public uint ShadingCount;
    public uint XobjectCount;
    public uint FormCount;
    public uint ResourcesObjId;
    public uint ObjectsSize;
    public bool Overflowed;

    public bool InError => Overflowed;

    public uint AddObject(VectorBuffer obj)
    {
        const uint Framing = 17 + 8 + 20;
        if (InError || obj.InError || (ulong)ObjectsSize + (uint)obj.Length + Framing > VectorBuffer.MaxDocumentSize)
        {
            Overflowed = true;
            return 0;
        }
        ObjectsSize += (uint)obj.Length + Framing;
        uint id = 5 + (uint)Objects.Count;
        Objects.Add(obj);
        return id;
    }

    public uint AddExtgstate(VectorBuffer obj)
    {
        uint idx = ExtgstateCount++;
        uint objId = AddObject(obj);
        ExtgstateDict.Append("/GS"u8);
        ExtgstateDict.AppendUnsigned(idx);
        ExtgstateDict.AppendC(' ');
        ExtgstateDict.AppendUnsigned(objId);
        ExtgstateDict.Append(" 0 R "u8);
        return idx;
    }

    public uint AddExtgstateAlpha(float alpha)
    {
        var obj = new VectorBuffer();
        obj.Append("<< /Type /ExtGState /ca "u8);
        obj.AppendNum(alpha, 4);
        obj.Append(" >>"u8);
        return AddExtgstate(obj);
    }

    /// <summary><c>hb_pdf_append_box</c>.</summary>
    public static void AppendBox(VectorBuffer buf, in HbExtents box, bool sized = false)
    {
        var b = new HbExtents(-32767f, -32767f, 32767f, 32767f);
        VectorGeometry.Union(ref b, box);
        buf.AppendNum(b.XMin);
        buf.AppendC(' ');
        buf.AppendNum(b.YMin);
        buf.AppendC(' ');
        buf.AppendNum(sized ? b.XMax - b.XMin : b.XMax);
        buf.AppendC(' ');
        buf.AppendNum(sized ? b.YMax - b.YMin : b.YMax);
    }

    public uint AddExtgstateGroup(ReadOnlySpan<byte> bm, uint maskId = 0, bool inverse = false, HbExtents? boxArg = null)
    {
        HbExtents box = boxArg ?? HbExtents.Void;
        if (maskId != 0 && inverse)
        {
            uint alphaIdx = AddExtgstateGroup(default, maskId);
            var stream = new VectorBuffer();
            stream.Append("1 g\n"u8);
            AppendBox(stream, box, true);
            stream.Append(" re f\n/GS"u8);
            stream.AppendUnsigned(alphaIdx);
            stream.Append(" gs\n0 g\n"u8);
            AppendBox(stream, box, true);
            stream.Append(" re f\n"u8);
            maskId = AddGroup(stream, true, box);
        }
        var obj = new VectorBuffer();
        obj.Append("<< /Type /ExtGState"u8);
        if (!bm.IsEmpty)
        {
            obj.Append(" /BM /"u8);
            obj.Append(bm);
        }
        if (maskId != 0)
        {
            obj.Append(inverse ? " /SMask << /Type /Mask /S /Luminosity /G "u8 : " /SMask << /Type /Mask /S /Alpha /G "u8);
            obj.AppendUnsigned(maskId);
            obj.Append(" 0 R >>"u8);
        }
        obj.Append(" >>"u8);
        return AddExtgstate(obj);
    }

    public uint AddGroup(VectorBuffer stream, bool gray = false, HbExtents? boxArg = null)
    {
        HbExtents box = boxArg ?? HbExtents.Void;
        if (ResourcesObjId == 0)
        {
            ResourcesObjId = AddObject(new VectorBuffer());
            if (ResourcesObjId == 0)
            {
                return 0;
            }
        }
        var form = new VectorBuffer();
        form.Append("<< /Type /XObject /Subtype /Form\n"u8);
        form.Append("/BBox ["u8);
        AppendBox(form, box);
        form.Append("]\n"u8);
        form.Append(gray ? "/Group << /S /Transparency /CS /DeviceGray /I true >>\n"u8
                         : "/Group << /S /Transparency /CS /DeviceRGB /I true >>\n"u8);
        form.Append("/Resources "u8);
        form.AppendUnsigned(ResourcesObjId);
        form.Append(" 0 R\n/Length "u8);
        form.AppendUnsigned((uint)stream.Length);
        form.Append(" >>\nstream\n"u8);
        form.Append(stream);
        form.Append("endstream"u8);
        return AddObject(form);
    }

    public bool AddFormGroup(VectorBuffer stream, out uint idx, out uint objId, HbExtents? box = null)
    {
        idx = 0;
        objId = 0;
        uint formId = AddGroup(stream, false, box);
        if (formId == 0)
        {
            return false;
        }
        objId = formId;
        idx = FormCount++;
        XobjectDict.Append("/Fm"u8);
        XobjectDict.AppendUnsigned(idx);
        XobjectDict.AppendC(' ');
        XobjectDict.AppendUnsigned(formId);
        XobjectDict.Append(" 0 R "u8);
        return true;
    }

    public uint AddExtgstateSmask(uint alphaShadingId, float bboxX, float bboxY, float bboxW, float bboxH, uint precision)
    {
        var formStream = new VectorBuffer();
        formStream.Append("/SHa sh\n"u8);
        var form = new VectorBuffer();
        form.Append("<< /Type /XObject /Subtype /Form\n"u8);
        form.Append("/BBox ["u8);
        form.AppendNum(bboxX, precision);
        form.AppendC(' ');
        form.AppendNum(bboxY, precision);
        form.AppendC(' ');
        form.AppendNum(bboxX + bboxW, precision);
        form.AppendC(' ');
        form.AppendNum(bboxY + bboxH, precision);
        form.Append("]\n/Group << /S /Transparency /CS /DeviceGray >>\n"u8);
        form.Append("/Resources << /Shading << /SHa "u8);
        form.AppendUnsigned(alphaShadingId);
        form.Append(" 0 R >> >>\n"u8);
        form.Append("/Length "u8);
        form.AppendUnsigned((uint)formStream.Length);
        form.Append(" >>\nstream\n"u8);
        form.Append(formStream);
        form.Append("endstream"u8);
        uint formId = AddObject(form);
        var gs = new VectorBuffer();
        gs.Append("<< /Type /ExtGState\n"u8);
        gs.Append("/SMask << /Type /Mask /S /Luminosity /G "u8);
        gs.AppendUnsigned(formId);
        gs.Append(" 0 R >> >>"u8);
        return AddExtgstate(gs);
    }

    public uint AddShading(VectorBuffer shading) => AddShadingById(AddObject(shading));

    public uint AddShadingById(uint objId)
    {
        uint idx = ShadingCount++;
        ShadingDict.Append("/SH"u8);
        ShadingDict.AppendUnsigned(idx);
        ShadingDict.AppendC(' ');
        ShadingDict.AppendUnsigned(objId);
        ShadingDict.Append(" 0 R "u8);
        return idx;
    }

    private static ReadOnlySpan<byte> HexDigits => "0123456789ABCDEF"u8;

    /// <summary><c>add_xobject_png_image</c>: an image XObject of PNG rows; <see cref="uint.MaxValue"/> on failure.</summary>
    public uint AddXobjectPngImage(ReadOnlySpan<byte> idat, uint width, uint height, uint colors, uint bits, bool hasAlpha,
        ref long budget, ReadOnlySpan<byte> plte, bool havePlte, ReadOnlySpan<byte> trns, bool haveTrns)
    {
        var colorStream = new VectorBuffer();
        var smaskStream = new VectorBuffer();
        if (hasAlpha && !PdfImage.SplitPngAlpha(colorStream, smaskStream, idat, width, height, colors, ref budget))
        {
            return uint.MaxValue;
        }
        uint idx = XobjectCount++;
        var obj = new VectorBuffer();
        obj.Append("<< /Type /XObject /Subtype /Image\n"u8);
        obj.Append("/Width "u8);
        obj.AppendUnsigned(width);
        obj.Append(" /Height "u8);
        obj.AppendUnsigned(height);
        obj.Append("\n/BitsPerComponent "u8);
        obj.AppendUnsigned(bits);
        obj.AppendC('\n');
        if (havePlte && plte.Length >= 3)
        {
            uint nEntries = (uint)plte.Length / 3;
            obj.Append("/ColorSpace [/Indexed /DeviceRGB "u8);
            obj.AppendUnsigned(nEntries - 1);
            obj.Append(" <"u8);
            for (int i = 0; i < nEntries * 3; i++)
            {
                obj.AppendC(HexDigits[plte[i] >> 4]);
                obj.AppendC(HexDigits[plte[i] & 0xF]);
            }
            obj.Append(">]\n"u8);
        }
        else
        {
            obj.Append("/ColorSpace "u8);
            uint colorChannels = hasAlpha ? colors - 1 : colors;
            obj.Append(colorChannels == 1 ? "/DeviceGray"u8 : "/DeviceRGB"u8);
            obj.AppendC('\n');
            if (!hasAlpha && !havePlte && haveTrns && trns.Length == 2 * colors)
            {
                obj.Append("/Mask ["u8);
                for (int i = 0; i < colors; i++)
                {
                    uint v = (((uint)trns[2 * i] << 8) | trns[(2 * i) + 1]) & ((1u << (int)bits) - 1);
                    if (i != 0)
                    {
                        obj.AppendC(' ');
                    }
                    obj.AppendUnsigned(v);
                    obj.AppendC(' ');
                    obj.AppendUnsigned(v);
                }
                obj.Append("]\n"u8);
            }
        }
        uint smaskId = 0;
        bool haveSmask = hasAlpha;
        if (!hasAlpha && havePlte && haveTrns && trns.Length != 0)
        {
            haveSmask = PdfImage.BuildIndexedSmask(smaskStream, idat, width, height, bits, trns, ref budget);
        }
        bool colorCompressed = hasAlpha && PdfImage.CompressImageStream(colorStream, ref budget);
        bool maskCompressed = haveSmask && PdfImage.CompressImageStream(smaskStream, ref budget);
        if (budget < 0)
        {
            return uint.MaxValue;
        }
        if (haveSmask)
        {
            var smaskObj = new VectorBuffer();
            smaskObj.Append("<< /Type /XObject /Subtype /Image\n"u8);
            smaskObj.Append("/Width "u8);
            smaskObj.AppendUnsigned(width);
            smaskObj.Append(" /Height "u8);
            smaskObj.AppendUnsigned(height);
            smaskObj.Append("\n/ColorSpace /DeviceGray /BitsPerComponent 8\n"u8);
            if (maskCompressed)
            {
                smaskObj.Append("/Filter /FlateDecode\n"u8);
            }
            smaskObj.Append("/Length "u8);
            smaskObj.AppendUnsigned((uint)smaskStream.Length);
            smaskObj.Append(" >>\nstream\n"u8);
            smaskObj.Append(smaskStream);
            smaskObj.Append("\nendstream"u8);
            if (!smaskObj.InError)
            {
                smaskId = AddObject(smaskObj);
            }
        }
        if (smaskId != 0)
        {
            obj.Append("/SMask "u8);
            obj.AppendUnsigned(smaskId);
            obj.Append(" 0 R\n"u8);
        }
        if (hasAlpha && smaskId == 0)
        {
            return uint.MaxValue;
        }
        if (!hasAlpha)
        {
            obj.Append("/Filter /FlateDecode\n"u8);
            obj.Append("/DecodeParms << /Predictor 15 /Colors "u8);
            obj.AppendUnsigned(colors);
            obj.Append(" /BitsPerComponent "u8);
            obj.AppendUnsigned(bits);
            obj.Append(" /Columns "u8);
            obj.AppendUnsigned(width);
            obj.Append(" >>\n"u8);
        }
        else if (colorCompressed)
        {
            obj.Append("/Filter /FlateDecode\n"u8);
        }
        ReadOnlySpan<byte> imageData = hasAlpha ? colorStream.Span : idat;
        obj.Append("/Length "u8);
        obj.AppendUnsigned((uint)imageData.Length);
        obj.Append(" >>\nstream\n"u8);
        obj.Append(imageData);
        obj.Append("\nendstream"u8);
        uint objId = AddObject(obj);
        if (objId == 0)
        {
            return uint.MaxValue;
        }
        XobjectDict.Append("/Im"u8);
        XobjectDict.AppendUnsigned(idx);
        XobjectDict.AppendC(' ');
        XobjectDict.AppendUnsigned(objId);
        XobjectDict.Append(" 0 R "u8);
        return idx;
    }
}

/// <summary>Port of hb-vector-paint-pdf-image.hh: PNG rows to PDF image samples.</summary>
internal static class PdfImage
{
    /// <summary><c>hb_pdf_decode_png_rows</c>: inflates and unfilters noninterlaced PNG rows.</summary>
    public static bool DecodePngRows(out byte[] rows, ReadOnlySpan<byte> idat, uint width, uint height, uint channels, uint bits, ref long budget)
    {
        rows = [];
        if (width == 0 || height == 0 || channels == 0 || channels > 4 || bits == 0 || bits > 8 || (bits < 8 && channels != 1))
        {
            return false;
        }
        ulong rowBits = ((ulong)width * (channels * bits)) + 7;
        if (rowBits > uint.MaxValue)
        {
            return false;
        }
        ulong rowBytes = rowBits / 8;
        ulong stride = rowBytes + 1;
        ulong dataLen = rowBytes * height;
        ulong rawLen = stride * height;
        if (stride > uint.MaxValue || dataLen > uint.MaxValue || dataLen > VectorBuffer.MaxDocumentSize || rawLen > uint.MaxValue)
        {
            return false;
        }
        if (!Raster.RasterBudget.Spend(ref budget, 2, (long)rawLen) || !Raster.RasterBudget.Spend(ref budget, 1, idat.Length))
        {
            return false;
        }
        byte[] output = new byte[rawLen];
        try
        {
            using var z = new ZLibStream(new MemoryStream(idat.ToArray()), CompressionMode.Decompress);
            int read = 0;
            while (read < output.Length)
            {
                int n = z.Read(output, read, output.Length - read);
                if (n <= 0)
                {
                    return false;
                }
                read += n;
            }
            if (z.ReadByte() >= 0)
            {
                return false;
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }
        for (uint y = 0; y < height; y++)
        {
            int row = (int)(y * stride);
            byte filter = output[row++];
            if (filter > 4)
            {
                return false;
            }
            int prev = y != 0 ? row - (int)stride : -1;
            for (int x = 0; x < (int)rowBytes; x++)
            {
                int a = x >= channels ? output[row + x - (int)channels] : 0;
                int b = prev >= 0 ? output[prev + x] : 0;
                int c = prev >= 0 && x >= channels ? output[prev + x - (int)channels] : 0;
                int predictor = filter switch
                {
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => 0,
                };
                output[row + x] = (byte)(output[row + x] + predictor);
            }
        }
        rows = output;
        return true;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary><c>hb_pdf_compress_image_stream</c> (zlib's <c>compress2</c> at <c>Z_BEST_SPEED</c>).</summary>
    public static bool CompressImageStream(VectorBuffer data, ref long budget)
    {
        if (data.Length < 256)
        {
            return false;
        }
        if (!Raster.RasterBudget.Spend(ref budget, 1, data.Length))
        {
            return false;
        }
        byte[] compressed = ZlibDeflate.Compress(data.Span);
        if (compressed.Length >= data.Length)
        {
            return false;
        }
        data.Shrink(0);
        data.Append(compressed);
        return true;
    }

    /// <summary><c>hb_pdf_split_png_alpha</c>: color and alpha streams of PNG rows with an alpha channel.</summary>
    public static bool SplitPngAlpha(VectorBuffer color, VectorBuffer alpha, ReadOnlySpan<byte> idat, uint width, uint height, uint channels, ref long budget)
    {
        if (channels != 2 && channels != 4)
        {
            return false;
        }
        if (!DecodePngRows(out byte[] rows, idat, width, height, channels, 8, ref budget))
        {
            return false;
        }
        uint pixels = width * height;
        uint colors = channels - 1;
        color.Resize((int)(pixels * colors));
        alpha.Resize((int)pixels);
        Span<byte> c = color.WritableSpan, a = alpha.WritableSpan;
        uint stride = (width * channels) + 1;
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                int pixel = (int)((y * stride) + 1 + (x * channels));
                uint index = (y * width) + x;
                rows.AsSpan(pixel, (int)colors).CopyTo(c[(int)(index * colors)..]);
                a[(int)index] = rows[pixel + (int)colors];
            }
        }
        return true;
    }

    /// <summary><c>hb_pdf_build_indexed_smask</c>.</summary>
    public static bool BuildIndexedSmask(VectorBuffer output, ReadOnlySpan<byte> idat, uint width, uint height, uint bits, ReadOnlySpan<byte> trns, ref long budget)
    {
        ulong pixels = (ulong)width * height;
        if (pixels > uint.MaxValue || pixels > VectorBuffer.MaxDocumentSize || !Raster.RasterBudget.Spend(ref budget, 1, (long)pixels))
        {
            return false;
        }
        if (!DecodePngRows(out byte[] rows, idat, width, height, 1, bits, ref budget))
        {
            return false;
        }
        output.Resize((int)pixels);
        Span<byte> o = output.WritableSpan;
        uint stride = (((width * bits) + 7) / 8) + 1;
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                uint bit = x * bits;
                uint index = (uint)(rows[(int)((y * stride) + 1 + (bit / 8))] >> (int)(8 - bits - (bit % 8))) & ((1u << (int)bits) - 1);
                o[(int)((y * width) + x)] = index < trns.Length ? trns[(int)index] : (byte)0xFF;
            }
        }
        return true;
    }
}

public sealed partial class VectorPaint
{
    private PdfResources? _pdfResources;

    private PdfResources PdfGetResources() => _pdfResources ??= new PdfResources();

    private void PdfEmitGlyphPath(Font font, uint glyph, VectorBuffer buf, out HbExtents extents)
    {
        extents = DrawGlyphPath(font, glyph);
        buf.Append(_path);
        _path.Clear();
    }

    private static void PdfEmptyPath(VectorBuffer body) => body.Append("0 0 0 0 re\n"u8);

    private static bool PdfTransformHasInverse(float xx, float yx, float xy, float yy)
    {
        float a = xx * yy, b = xy * yx;
        float det = a - b;
        return float.IsFinite(det) && MathF.Abs(det) > 1e-6f * (MathF.Abs(a) + MathF.Abs(b));
    }

    private void PdfPushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (!PdfTransformHasInverse(xx, yx, xy, yy))
        {
            PdfPushClipRectangle(0, 0, 0, 0);
            return;
        }
        VectorBuffer body = CurrentBody;
        uint start = (uint)body.Length;
        uint sprec = body.ScalePrecision;
        body.Append("q\n"u8);
        body.AppendNum(xx, sprec);
        body.AppendC(' ');
        body.AppendNum(yx, sprec);
        body.AppendC(' ');
        body.AppendNum(xy, sprec);
        body.AppendC(' ');
        body.AppendNum(yy, sprec);
        body.AppendC(' ');
        body.AppendNum(Sx(dx));
        body.AppendC(' ');
        body.AppendNum(Sy(dy));
        body.Append(" cm\n"u8);
        TransformOpened(start, new PaintTransform(xx, yx, xy, yy, Sx(dx), Sy(dy)));
    }

    private void PdfPopTransform()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (ScopeClosed())
        {
            CurrentBody.Append("Q\n"u8);
        }
    }

    /// <summary>Sets the fill alpha with an ExtGState, in a q/Q scope; returns whether it opened one.</summary>
    private bool PdfBeginAlpha(VectorBuffer body, float a)
    {
        if (a < 1f - (1f / 512f))
        {
            PdfResources res = PdfGetResources();
            uint gsIdx = res.AddExtgstateAlpha(a);
            body.Append("q\n"u8);
            body.Append("/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
            return true;
        }
        return false;
    }

    private static void PdfAppendRgb(VectorBuffer body, Color c)
    {
        body.AppendNum(c.Red / 255f, 4);
        body.AppendC(' ');
        body.AppendNum(c.Green / 255f, 4);
        body.AppendC(' ');
        body.AppendNum(c.Blue / 255f, 4);
        body.Append(" rg\n"u8);
    }

    private void PdfFillGlyph(uint glyph, Font font, Color c)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        float a = c.Alpha / 255f;
        if (a < 1f / 255f)
        {
            return;
        }
        VectorBuffer body = CurrentBody;
        bool scoped = PdfBeginAlpha(body, a);
        PdfAppendRgb(body, c);
        PdfEmitGlyphPath(font, glyph, body, out HbExtents extents);
        body.Append("f\n"u8);
        if (scoped)
        {
            body.Append("Q\n"u8);
        }
        Painted(extents);
    }

    private void PdfPushClipGlyph(uint glyph, Font font)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        VectorBuffer body = CurrentBody;
        uint start = (uint)body.Length;
        body.Append("q\n"u8);
        PdfEmitGlyphPath(font, glyph, body, out HbExtents extents);
        if (extents.IsVoid)
        {
            PdfEmptyPath(body);
        }
        body.Append("W n\n"u8);
        ClipOpened(start, extents);
    }

    private void PdfPushClipRectangle(float xmin, float ymin, float xmax, float ymax)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        VectorBuffer body = CurrentBody;
        uint start = (uint)body.Length;
        body.Append("q\n"u8);
        body.AppendNum(Sx(xmin));
        body.AppendC(' ');
        body.AppendNum(Sy(ymin));
        body.AppendC(' ');
        body.AppendNum(Sx(xmax - xmin));
        body.AppendC(' ');
        body.AppendNum(Sy(ymax - ymin));
        body.Append(" re W n\n"u8);
        ClipOpened(start, new HbExtents(HbFloat.Min(Sx(xmin), Sx(xmax)), HbFloat.Min(Sy(ymin), Sy(ymax)),
            HbFloat.Max(Sx(xmin), Sx(xmax)), HbFloat.Max(Sy(ymin), Sy(ymax))));
    }

    private IGlyphOutlineSink? PdfPushClipPathStart()
    {
        if (!EnsureInitialized())
        {
            return null;
        }
        VectorBuffer body = CurrentBody;
        uint start = (uint)body.Length;
        body.Append("q\n"u8);
        ScopeOpened(start);
        _clipPathSink.Set(VectorFormat.Pdf, body, Precision, _xScaleFactor, _yScaleFactor, this, trackExtents: true);
        _clipPathSinkHasExtents = true;
        return _clipPathSink;
    }

    private void PdfPushClipPathEnd()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (_clipPathSinkHasExtents && _clipPathSink.Extents.IsVoid)
        {
            PdfEmptyPath(CurrentBody);
        }
        CurrentBody.Append("W n\n"u8);
        if (_clipPathSinkHasExtents)
        {
            _clipPathSinkHasExtents = false;
            ScopeExtended(_clipPathSink.Extents);
        }
    }

    private void PdfSolidColor(Color c)
    {
        VectorBuffer body = CurrentBody;
        float a = c.Alpha / 255f;
        if (a < 1f / 255f)
        {
            return;
        }
        bool scoped = PdfBeginAlpha(body, a);
        PdfAppendRgb(body, c);
        body.Append("-32767 -32767 65534 65534 re f\n"u8);
        if (scoped)
        {
            body.Append("Q\n"u8);
        }
        Painted();
    }

    private void PdfColor(Color color)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        PdfSolidColor(color);
    }

    private bool PdfImage(ReadOnlySpan<byte> data, uint width, uint height, Tag format, GlyphExtents? extentsArg)
    {
        if (format != PaintImageFormat.Png)
        {
            return false;
        }
        if (extentsArg is not { } extents || width == 0 || height == 0)
        {
            return false;
        }
        if (!EnsureInitialized())
        {
            return false;
        }
        PdfResources res = PdfGetResources();
        if (res.InError || _budgetRemaining < 0)
        {
            return false;
        }
        int len = data.Length;
        if (len < 8)
        {
            return false;
        }
        ReadOnlySpan<byte> sig = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!data[..8].SequenceEqual(sig))
        {
            return false;
        }
        uint pngW = 0, pngH = 0, colors = 3, bits = 8;
        byte colorType = 2;
        bool hasAlpha = false;
        ReadOnlySpan<byte> plte = default, trns = default;
        bool havePlte = false, haveTrns = false;
        var idat = new VectorBuffer();
        int pos = 8;
        while (len - pos >= 12)
        {
            uint chunkLen = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            uint chunkType = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 4)..]);
            if (chunkLen > (uint)(len - pos - 12))
            {
                break;
            }
            ReadOnlySpan<byte> chunk = data.Slice(pos + 8, (int)chunkLen);
            if (chunkType == 0x49484452u)
            {
                if (chunkLen < 13)
                {
                    return false;
                }
                pngW = BinaryPrimitives.ReadUInt32BigEndian(chunk);
                pngH = BinaryPrimitives.ReadUInt32BigEndian(chunk[4..]);
                bits = chunk[8];
                colorType = chunk[9];
                if (bits != 8 && !((bits == 1 || bits == 2 || bits == 4) && (colorType == 0 || colorType == 3)))
                {
                    return false;
                }
                switch (colorType)
                {
                    case 0:
                        colors = 1;
                        hasAlpha = false;
                        break;
                    case 2:
                        colors = 3;
                        hasAlpha = false;
                        break;
                    case 3:
                        colors = 1;
                        hasAlpha = false;
                        break;
                    case 4:
                        colors = 2;
                        hasAlpha = true;
                        break;
                    case 6:
                        colors = 4;
                        hasAlpha = true;
                        break;
                    default:
                        return false;
                }
                if (chunk[10] != 0 || chunk[11] != 0 || chunk[12] != 0)
                {
                    return false;
                }
            }
            else if (chunkType == 0x504C5445u)
            {
                plte = chunk;
                havePlte = true;
            }
            else if (chunkType == 0x74524E53u)
            {
                trns = chunk;
                haveTrns = true;
            }
            else if (chunkType == 0x49444154u)
            {
                idat.Append(chunk);
            }
            else if (chunkType == 0x49454E44u)
            {
                break;
            }
            pos += 12 + (int)chunkLen;
        }
        if (pngW == 0 || pngH == 0 || idat.Length == 0 || idat.InError)
        {
            return false;
        }
        if (colorType != 3)
        {
            plte = default;
            havePlte = false;
        }
        else if (!havePlte)
        {
            trns = default;
            haveTrns = false;
        }
        uint imIdx = res.AddXobjectPngImage(idat.Span, pngW, pngH, colors, bits, hasAlpha, ref _budgetRemaining, plte, havePlte, trns, haveTrns);
        if (imIdx == uint.MaxValue)
        {
            return false;
        }
        VectorBuffer body = CurrentBody;
        body.Append("q\n"u8);
        float ix = extents.XBearing;
        float iy = (float)extents.YBearing + (float)extents.Height;
        float iw = extents.Width;
        float ih = -(float)extents.Height;
        body.AppendNum(Sx(iw));
        body.Append(" 0 0 "u8);
        body.AppendNum(Sy(ih));
        body.AppendC(' ');
        body.AppendNum(Sx(ix));
        body.AppendC(' ');
        body.AppendNum(Sy(iy));
        body.Append(" cm\n"u8);
        body.Append("/Im"u8);
        body.AppendUnsigned(imIdx);
        body.Append(" Do\nQ\n"u8);
        HbExtents e = VectorGeometry.FromGlyphExtents(extents);
        Painted(new HbExtents(HbFloat.Min(Sx(e.XMin), Sx(e.XMax)), HbFloat.Min(Sy(e.YMin), Sy(e.YMax)),
            HbFloat.Max(Sx(e.XMin), Sx(e.XMax)), HbFloat.Max(Sy(e.YMin), Sy(e.YMax))));
        return true;
    }

    // ---- Gradient helpers.

    private static bool PdfGradientNeedsAlpha(ReadOnlySpan<ColorStop> stops)
    {
        foreach (ColorStop s in stops)
        {
            if (s.Color.Alpha != 255)
            {
                return true;
            }
        }
        return false;
    }

    private static bool PdfColorLineEndsLate(ReadOnlySpan<ColorStop> stops)
    {
        int count = stops.Length;
        if (count < 2)
        {
            return false;
        }
        const float T = 255f / 256;
        int i = count - 1;
        while (i > 1 && stops[i - 1].Offset > T)
        {
            i--;
        }
        ColorStop a = stops[i - 1], b = stops[i];
        float k = b.Offset > a.Offset ? HbFloat.Clamp((T - a.Offset) / (b.Offset - a.Offset), 0f, 1f) : 1f;
        Span<float> there = stackalloc float[4];
        Span<float> last = stackalloc float[4];
        for (int c = 0; c < 4; c++)
        {
            float v0 = (float)((a.Color.Value >> (8 * c)) & 0xFF);
            float v1 = (float)((b.Color.Value >> (8 * c)) & 0xFF);
            there[c] = v0 + (k * (v1 - v0));
            last[c] = (float)((stops[count - 1].Color.Value >> (8 * c)) & 0xFF);
        }
        if (MathF.Abs(there[0] - last[0]) > 2f)
        {
            return true;
        }
        for (int c = 1; c < 4; c++)
        {
            if (MathF.Abs((there[c] * there[0]) - (last[c] * last[0])) > 2f * 255f)
            {
                return true;
            }
        }
        return false;
    }

    private void PdfPadColorLine(ref float x0, ref float y0, ref float r0, ref float x1, ref float y1, ref float r1, bool radial)
    {
        Span<ColorStop> stops = _colorStopsScratch.Span;
        int count = stops.Length;
        int first = 1, last = 1;
        while (first < count && stops[first].Offset == stops[0].Offset)
        {
            first++;
        }
        while (last < count && stops[count - 1 - last].Offset == stops[count - 1].Offset)
        {
            last++;
        }
        if (first + last > count)
        {
            return;
        }
        float atStart = first > 1 ? 1f / 16 : 0f;
        float atEnd = last > 1 ? 1f / 16 : PdfColorLineEndsLate(stops) ? 1f / 128 : 0f;
        if (radial)
        {
            float dr = r1 - r0;
            if (dr > 0f && !(r0 > 0f))
            {
                atStart = 0f;
            }
            if (dr < 0f && !(r1 > 0f))
            {
                atEnd = 0f;
            }
        }
        if (atStart == 0f && atEnd == 0f && first == 1 && last == 1)
        {
            return;
        }
        float before = atStart / (1f - atStart - atEnd);
        float after = atEnd / (1f - atStart - atEnd);
        if (radial)
        {
            float dr = r1 - r0;
            if (dr > 0f)
            {
                before = HbFloat.Min(before, r0 / (2 * dr));
            }
            if (dr < 0f)
            {
                after = HbFloat.Min(after, r1 / (-2 * dr));
            }
        }
        var output = new ColorStopList();
        int i = 0, end = count;
        if (first > 1)
        {
            if (before > 0f)
            {
                output.Add(stops[0] with { Offset = -before });
            }
            else
            {
                i = first - 1;
            }
        }
        if (last > 1 && !(after > 0f))
        {
            end = count - (last - 1);
        }
        for (; i < end; i++)
        {
            output.Add(stops[i]);
        }
        if (after > 0f)
        {
            output.Add(stops[count - 1] with { Offset = 1f + after });
        }
        Span<ColorStop> o = output.Span;
        for (int j = 0; j < o.Length; j++)
        {
            o[j] = o[j] with { Offset = (o[j].Offset + before) / (1f + before + after) };
        }
        _colorStopsScratch.Swap(output);
        float dx = x1 - x0, dy = y1 - y0;
        x0 -= before * dx;
        y0 -= before * dy;
        x1 += after * dx;
        y1 += after * dy;
        if (radial)
        {
            float dr = r1 - r0;
            r0 -= before * dr;
            r1 += after * dr;
        }
    }

    private static List<int> PdfColorLinePieces(ReadOnlySpan<ColorStop> stops)
    {
        var pieces = new List<int>();
        var start = new VectorBuffer();
        var end = new VectorBuffer();
        if (stops.Length != 0)
        {
            start.AppendNum(stops[0].Offset, 4);
        }
        for (int i = 0; i + 1 < stops.Length; i++)
        {
            end.Clear();
            end.AppendNum(stops[i + 1].Offset, 4);
            if (start.Span.SequenceEqual(end.Span))
            {
                continue;
            }
            pieces.Add(i);
            (start, end) = (end, start);
        }
        return pieces;
    }

    private HbExtents PdfClipBox()
    {
        HbExtents box = HbExtents.Void;
        BoxAround(OpenClips, CurrentCtm, ref box);
        return box;
    }

    private uint PdfAddGradientSmask(PdfResources res, uint alphaShId, float x, float y)
    {
        const float R = 32767f;
        float bx = x - R - 1, by = y - R - 1, bw = 2 * (R + 1), bh = 2 * (R + 1);
        HbExtents box = PdfClipBox();
        if (!box.IsVoid && !(bx <= box.XMin && by <= box.YMin && box.XMax <= bx + bw && box.YMax <= by + bh))
        {
            float x1 = HbFloat.Max(bx + bw, box.XMax), y1 = HbFloat.Max(by + bh, box.YMax);
            bx = HbFloat.Min(bx, box.XMin);
            by = HbFloat.Min(by, box.YMin);
            bw = x1 - bx;
            bh = y1 - by;
        }
        return res.AddExtgstateSmask(alphaShId, bx, by, bw, bh, Precision);
    }

    private static void PdfAlphaFunction(VectorBuffer obj, float a0, float a1)
    {
        obj.Append("<< /FunctionType 2 /Domain [0 1] /N 1\n"u8);
        obj.Append("/C0 ["u8);
        obj.AppendNum(a0, 4);
        obj.Append("]\n/C1 ["u8);
        obj.AppendNum(a1, 4);
        obj.Append("] >>"u8);
    }

    private static void PdfColorFunction(VectorBuffer obj, Color c0, Color c1)
    {
        obj.Append("<< /FunctionType 2 /Domain [0 1] /N 1\n"u8);
        obj.Append("/C0 ["u8);
        obj.AppendNum(c0.Red / 255f, 4);
        obj.AppendC(' ');
        obj.AppendNum(c0.Green / 255f, 4);
        obj.AppendC(' ');
        obj.AppendNum(c0.Blue / 255f, 4);
        obj.Append("]\n/C1 ["u8);
        obj.AppendNum(c1.Red / 255f, 4);
        obj.AppendC(' ');
        obj.AppendNum(c1.Green / 255f, 4);
        obj.AppendC(' ');
        obj.AppendNum(c1.Blue / 255f, 4);
        obj.Append("] >>"u8);
    }

    /// <summary>
    /// <c>hb_pdf_build_gradient_function_from_stops</c> (colors) and
    /// <c>hb_pdf_build_alpha_gradient_function_from_stops</c> (alphas).
    /// </summary>
    private uint PdfBuildFunction(PdfResources res, bool alpha)
    {
        ReadOnlySpan<ColorStop> stops = _colorStopsScratch.Span;
        int count = stops.Length;
        void Piece(VectorBuffer obj, Color c0, Color c1)
        {
            if (alpha)
            {
                PdfAlphaFunction(obj, c0.Alpha / 255f, c1.Alpha / 255f);
            }
            else
            {
                PdfColorFunction(obj, c0, c1);
            }
        }
        if (count < 2)
        {
            var obj = new VectorBuffer();
            if (alpha)
            {
                float a = count != 0 ? stops[0].Color.Alpha / 255f : 1f;
                PdfAlphaFunction(obj, a, a);
            }
            else
            {
                Color c = count != 0 ? stops[0].Color : HarfBuzz.Color.FromBgra(0, 0, 0, 255);
                PdfColorFunction(obj, c, c);
            }
            return res.AddObject(obj);
        }
        List<int> pieces = PdfColorLinePieces(stops);
        if (pieces.Count < 2)
        {
            int i = pieces.Count != 0 ? pieces[0] : 0;
            int j = pieces.Count != 0 ? i + 1 : count - 1;
            var obj = new VectorBuffer();
            Piece(obj, stops[i].Color, stops[j].Color);
            return res.AddObject(obj);
        }
        var subFuncIds = new List<uint>();
        foreach (int i in pieces)
        {
            var sub = new VectorBuffer();
            Piece(sub, stops[i].Color, stops[i + 1].Color);
            subFuncIds.Add(res.AddObject(sub));
        }
        var st = new VectorBuffer();
        st.Append("<< /FunctionType 3 /Domain [0 1]\n"u8);
        st.Append("/Functions ["u8);
        for (int i = 0; i < subFuncIds.Count; i++)
        {
            if (i != 0)
            {
                st.AppendC(' ');
            }
            st.AppendUnsigned(subFuncIds[i]);
            st.Append(" 0 R"u8);
        }
        st.Append(alpha ? "]\n/Bounds ["u8 : "]\n"u8);
        if (!alpha)
        {
            st.Append("/Bounds ["u8);
        }
        for (int i = 1; i < subFuncIds.Count; i++)
        {
            if (i > 1)
            {
                st.AppendC(' ');
            }
            st.AppendNum(stops[pieces[i]].Offset, 4);
        }
        st.Append(alpha ? "]\n/Encode ["u8 : "]\n"u8);
        if (!alpha)
        {
            st.Append("/Encode ["u8);
        }
        for (int i = 0; i < subFuncIds.Count; i++)
        {
            if (i != 0)
            {
                st.AppendC(' ');
            }
            st.Append("0 1"u8);
        }
        st.Append("] >>"u8);
        return res.AddObject(st);
    }

    // ---- Gradients that repeat.

    private const int GradientMaxPeriods = 256;
    private const double GradientPeriodOverlap = 1.0 / 64;

    private struct GradientSpan
    {
        public int First, Last;
        public double T0, T1;

        public static GradientSpan Default => new() { First = 0, Last = 1, T0 = 0, T1 = 1 };

        public bool Set(double tmin, double tmax)
        {
            if (!(tmin <= tmax))
            {
                return false;
            }
            const double Limit = 1 << 20;
            tmin = HbFloat.Clamp(tmin, -Limit, Limit);
            tmax = HbFloat.Clamp(tmax, -Limit, Limit);
            First = (int)Math.Floor(tmin);
            Last = (int)Math.Ceiling(tmax);
            if (First == Last)
            {
                Last++;
            }
            if (Last - First > GradientMaxPeriods)
            {
                int nearest = (int)Math.Floor(HbFloat.Clamp(0.5, tmin, tmax));
                First = Math.Min(Math.Max(nearest - (GradientMaxPeriods / 2), First), Last - GradientMaxPeriods);
                Last = First + GradientMaxPeriods;
            }
            T0 = First;
            T1 = Last;
            return true;
        }
    }

    private bool PdfLinearGradientSpan(float x0, float y0, float x1, float y1, ref GradientSpan span)
    {
        double dx = (double)x1 - x0, dy = (double)y1 - y0;
        double len2 = (dx * dx) + (dy * dy);
        if (!(len2 > 0.0))
        {
            return false;
        }
        double tmin = double.NegativeInfinity, tmax = double.PositiveInfinity;
        Span<float> x = stackalloc float[4];
        Span<float> y = stackalloc float[4];
        switch (ClipCorners(x, y))
        {
            case HbBounds.BoundsStatus.Empty:
                return false;
            case HbBounds.BoundsStatus.Unbounded:
                break;
            case HbBounds.BoundsStatus.Bounded:
                tmin = double.PositiveInfinity;
                tmax = double.NegativeInfinity;
                for (int i = 0; i < 4; i++)
                {
                    double t = ((((double)x[i] - x0) * dx) + (((double)y[i] - y0) * dy)) / len2;
                    tmin = HbFloat.Min(tmin, t);
                    tmax = HbFloat.Max(tmax, t);
                }
                break;
        }
        return span.Set(tmin, tmax);
    }

    private static void PdfCirclesTouching(ReadOnlySpan<float> qx, ReadOnlySpan<float> qy, double cx, double cy, double r,
        double dx, double dy, double dr, out double tmin, out double tmax)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        void Add(double t)
        {
            lo = HbFloat.Min(lo, t);
            hi = HbFloat.Max(hi, t);
        }
        bool Exists(double t) => r + (t * dr) >= 0.0;
        Span<double> px = stackalloc double[4];
        Span<double> py = stackalloc double[4];
        for (int i = 0; i < 4; i++)
        {
            px[i] = (double)qx[i] - cx;
            py[i] = (double)qy[i] - cy;
        }
        double a = (dx * dx) + (dy * dy) - (dr * dr);
        bool flat = Math.Abs(a) <= 1e-9 * ((dx * dx) + (dy * dy) + (dr * dr));
        bool before = false, after = false;
        for (int i = 0; i < 4; i++)
        {
            double b = (px[i] * dx) + (py[i] * dy) + (r * dr);
            double c = (px[i] * px[i]) + (py[i] * py[i]) - (r * r);
            if (flat)
            {
                if (b <= 0.0)
                {
                    before = true;
                }
                if (b >= 0.0)
                {
                    after = true;
                }
                if (b != 0.0 && Exists(c / (2.0 * b)))
                {
                    Add(c / (2.0 * b));
                }
                continue;
            }
            double d = (b * b) - (a * c);
            if (d < 0.0)
            {
                continue;
            }
            double q = b + (b < 0.0 ? -Math.Sqrt(d) : Math.Sqrt(d));
            if (Exists(q / a))
            {
                Add(q / a);
            }
            if (q != 0.0 && Exists(c / q))
            {
                Add(c / q);
            }
        }
        if (flat && before && after)
        {
            Add(dr > 0.0 ? double.PositiveInfinity : double.NegativeInfinity);
        }
        double area = 0.0;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) & 3;
            area += (px[i] * py[j]) - (px[j] * py[i]);
        }
        double outSign = area < 0.0 ? -1.0 : 1.0;
        double tf = dr != 0.0 ? -r / dr : 0.0;
        bool pointInside = dr != 0.0;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) & 3;
            double ex = px[j] - px[i], ey = py[j] - py[i];
            double len = Math.Sqrt((ex * ex) + (ey * ey));
            if (!(len > 0.0))
            {
                continue;
            }
            double nx = outSign * ey / len, ny = -outSign * ex / len;
            if ((((tf * dx) - px[i]) * nx) + (((tf * dy) - py[i]) * ny) > 0.0)
            {
                pointInside = false;
            }
            double den = (dx * nx) + (dy * ny) - dr;
            if (den == 0.0)
            {
                continue;
            }
            double t = (r + (px[i] * nx) + (py[i] * ny)) / den;
            if (!Exists(t))
            {
                continue;
            }
            double rt = r + (t * dr);
            double along = (((t * dx) - (rt * nx) - px[i]) * ex) + (((t * dy) - (rt * ny) - py[i]) * ey);
            if (along >= 0.0 && along <= len * len)
            {
                Add(t);
            }
        }
        if (pointInside)
        {
            Add(tf);
        }
        tmin = lo;
        tmax = hi;
    }

    private bool PdfRadialGradientSpan(float x0, float y0, float r0, float x1, float y1, float r1, ref GradientSpan span)
    {
        double dx = (double)x1 - x0;
        double dy = (double)y1 - y0;
        double dr = (double)r1 - r0;
        if (dx == 0.0 && dy == 0.0 && dr == 0.0)
        {
            return false;
        }
        double tmin = double.NegativeInfinity, tmax = double.PositiveInfinity;
        Span<float> x = stackalloc float[4];
        Span<float> y = stackalloc float[4];
        switch (ClipCorners(x, y))
        {
            case HbBounds.BoundsStatus.Empty:
                return false;
            case HbBounds.BoundsStatus.Unbounded:
                break;
            case HbBounds.BoundsStatus.Bounded:
                PdfCirclesTouching(x, y, x0, y0, r0, dx, dy, dr, out tmin, out tmax);
                break;
        }
        double tf = dr != 0.0 ? -(double)r0 / dr : 0.0;
        if (dr > 0.0)
        {
            tmin = HbFloat.Max(tmin, tf);
        }
        else if (dr < 0.0)
        {
            tmax = HbFloat.Min(tmax, tf);
        }
        if (!span.Set(tmin, tmax))
        {
            return false;
        }
        if (dr > 0.0)
        {
            span.T0 = HbFloat.Max(span.T0, tf);
        }
        else if (dr < 0.0)
        {
            span.T1 = HbFloat.Min(span.T1, tf);
        }
        return span.T0 < span.T1;
    }

    private static uint PdfBuildPeriodFunction(PdfResources res, uint funcId, bool firstBackwards, bool secondBackwards)
    {
        var obj = new VectorBuffer();
        obj.Append("<< /FunctionType 3 /Domain [0 2]\n/Functions ["u8);
        obj.AppendUnsigned(funcId);
        obj.Append(" 0 R "u8);
        obj.AppendUnsigned(funcId);
        obj.Append(" 0 R]\n/Bounds [1]\n/Encode ["u8);
        obj.Append(firstBackwards ? "1 0 "u8 : "0 1 "u8);
        obj.Append(secondBackwards ? "1 0"u8 : "0 1"u8);
        obj.Append("] >>"u8);
        return res.AddObject(obj);
    }

    /// <summary><c>hb_pdf_gradient_periods_t</c>.</summary>
    private sealed class GradientPeriods
    {
        public readonly uint ShadingType;
        public readonly float[] C0 = new float[3], C1 = new float[3];
        public GradientSpan Span;
        public readonly bool Reflect;
        public readonly bool Nested;
        public readonly bool Backwards;

        public GradientPeriods(uint shadingType, ReadOnlySpan<float> c0, ReadOnlySpan<float> c1, in GradientSpan span, bool reflect)
        {
            ShadingType = shadingType;
            Span = span;
            Reflect = reflect;
            double dx = (double)c1[0] - c0[0];
            double dy = (double)c1[1] - c0[1];
            double dr = (double)c1[2] - c0[2];
            Nested = shadingType == 3 && (dx * dx) + (dy * dy) < dr * dr;
            Backwards = Nested && dr < 0.0;
            for (int i = 0; i < 3; i++)
            {
                C0[i] = Backwards ? c1[i] : c0[i];
                C1[i] = Backwards ? c0[i] : c1[i];
            }
            if (Backwards)
            {
                Span.First = 1 - span.Last;
                Span.Last = 1 - span.First;
                Span.T0 = 1.0 - span.T1;
                Span.T1 = 1.0 - span.T0;
            }
        }

        public void AddShadings(VectorPaint paint, PdfResources res, ReadOnlySpan<byte> colorSpace, uint funcId, VectorBuffer output)
        {
            Span<uint> funcIds = stackalloc uint[2];
            funcIds[0] = PdfBuildPeriodFunction(res, funcId, Backwards, Backwards != Reflect);
            funcIds[1] = !Reflect ? funcIds[0] : PdfBuildPeriodFunction(res, funcId, !Backwards, Backwards);
            if (ShadingType == 2)
            {
                AddAxialShadings(paint, res, colorSpace, funcIds, output);
            }
            else
            {
                AddRadialShadings(paint, res, colorSpace, funcIds, output);
            }
        }

        private void AddAxialShadings(VectorPaint paint, PdfResources res, ReadOnlySpan<byte> colorSpace, ReadOnlySpan<uint> funcIds, VectorBuffer output)
        {
            double x = paint.Sx(C0[0]), y = paint.Sy(C0[1]);
            double dx = paint.Sx(C1[0]) - x;
            double dy = paint.Sy(C1[1]) - y;
            const double End = 1.0 + GradientPeriodOverlap;
            uint precision = paint.Precision + 2;
            PaintTransform ctm = paint.CurrentCtm;
            double det = ((double)ctm.XX * ctm.YY) - ((double)ctm.XY * ctm.YX);
            bool inRoot = (ctm.XY != 0f || ctm.YX != 0f) && Math.Abs(det) > 1e-12;
            if (inRoot)
            {
                double len2 = (dx * dx) + (dy * dy);
                double gx = (((double)ctm.YY * dx) - ((double)ctm.YX * dy)) / (det * len2);
                double gy = ((-(double)ctm.XY * dx) + ((double)ctm.XX * dy)) / (det * len2);
                double g2 = (gx * gx) + (gy * gy);
                double rx = ((double)ctm.XX * x) + ((double)ctm.XY * y) + ctm.X0;
                double ry = ((double)ctm.YX * x) + ((double)ctm.YY * y) + ctm.Y0;
                x = rx;
                y = ry;
                dx = gx / g2;
                dy = gy / g2;
                uint sprec = output.ScalePrecision;
                output.Append("q\n"u8);
                output.AppendNum((float)((double)ctm.YY / det), sprec);
                output.AppendC(' ');
                output.AppendNum((float)(-(double)ctm.YX / det), sprec);
                output.AppendC(' ');
                output.AppendNum((float)(-(double)ctm.XY / det), sprec);
                output.AppendC(' ');
                output.AppendNum((float)((double)ctm.XX / det), sprec);
                output.AppendC(' ');
                output.AppendNum((float)((((double)ctm.XY * ctm.Y0) - ((double)ctm.YY * ctm.X0)) / det), precision);
                output.AppendC(' ');
                output.AppendNum((float)((((double)ctm.YX * ctm.X0) - ((double)ctm.XX * ctm.Y0)) / det), precision);
                output.Append(" cm\n"u8);
            }
            Span<uint> shIdx = stackalloc uint[2];
            for (int i = 0; i < 2; i++)
            {
                if (i != 0 && funcIds[1] == funcIds[0])
                {
                    shIdx[1] = shIdx[0];
                    break;
                }
                var sh = new VectorBuffer();
                sh.Append("<< /ShadingType 2 /ColorSpace "u8);
                sh.Append(colorSpace);
                sh.Append("\n/Coords ["u8);
                sh.AppendNum((float)x, precision);
                sh.AppendC(' ');
                sh.AppendNum((float)y, precision);
                sh.AppendC(' ');
                sh.AppendNum((float)(x + (End * dx)), precision);
                sh.AppendC(' ');
                sh.AppendNum((float)(y + (End * dy)), precision);
                sh.Append("]\n/Function "u8);
                sh.AppendUnsigned(funcIds[i]);
                sh.Append(" 0 R\n/Domain [0 "u8);
                sh.AppendNum((float)End, 4);
                sh.Append("]\n>>"u8);
                shIdx[i] = res.AddShading(sh);
            }
            for (int k = Span.First; k < Span.Last; k++)
            {
                if (k != 0)
                {
                    output.Append("q\n1 0 0 1 "u8);
                    output.AppendNum((float)(k * dx), precision);
                    output.AppendC(' ');
                    output.AppendNum((float)(k * dy), precision);
                    output.Append(" cm\n"u8);
                }
                output.Append("/SH"u8);
                output.AppendUnsigned(shIdx[k & 1]);
                output.Append(k != 0 ? " sh\nQ\n"u8 : " sh\n"u8);
            }
            if (inRoot)
            {
                output.Append("Q\n"u8);
            }
        }

        private void AddRadialShadings(VectorPaint paint, PdfResources res, ReadOnlySpan<byte> colorSpace, ReadOnlySpan<uint> funcIds, VectorBuffer output)
        {
            double dx = (double)C1[0] - C0[0];
            double dy = (double)C1[1] - C0[1];
            double dr = (double)C1[2] - C0[2];
            double overlap = Nested ? GradientPeriodOverlap : 0.5;
            Span<double> t = stackalloc double[2];
            for (int n = Span.First; n < Span.Last; n++)
            {
                int k = Nested ? Span.First + Span.Last - 1 - n : n;
                t[0] = HbFloat.Max((double)k, Span.T0);
                t[1] = HbFloat.Min((double)k + 1.0 + overlap, Span.T1);
                var sh = new VectorBuffer();
                sh.Append("<< /ShadingType 3 /ColorSpace "u8);
                sh.Append(colorSpace);
                sh.Append("\n/Coords ["u8);
                for (int i = 0; i < 2; i++)
                {
                    if (i != 0)
                    {
                        sh.AppendC(' ');
                    }
                    sh.AppendNum(paint.Sx((float)(C0[0] + (t[i] * dx))));
                    sh.AppendC(' ');
                    sh.AppendNum(paint.Sy((float)(C0[1] + (t[i] * dy))));
                    sh.AppendC(' ');
                    sh.AppendNum(paint.Sx((float)HbFloat.Max(C0[2] + (t[i] * dr), 0.0)));
                }
                sh.Append("]\n/Function "u8);
                sh.AppendUnsigned(funcIds[k & 1]);
                sh.Append(" 0 R\n/Domain ["u8);
                sh.AppendNum((float)(t[0] - k), 4);
                sh.AppendC(' ');
                sh.AppendNum((float)(t[1] - k), 4);
                sh.Append(Nested ? "]\n/Extend [true false]\n>>"u8 : "]\n>>"u8);
                output.Append("/SH"u8);
                output.AppendUnsigned(res.AddShading(sh));
                output.Append(" sh\n"u8);
            }
        }
    }

    private void PdfPaintGradientPeriods(PdfResources res, GradientPeriods periods, uint funcId)
    {
        VectorBuffer body = CurrentBody;
        var colors = new VectorBuffer();
        periods.AddShadings(this, res, "/DeviceRGB"u8, funcId, colors);
        bool needsAlpha = PdfGradientNeedsAlpha(_colorStopsScratch.Span);
        Painted();
        if (periods.ShadingType == 2 && !needsAlpha)
        {
            body.Append(colors);
            return;
        }
        HbExtents box = PdfClipBox();
        if (!res.AddFormGroup(colors, out uint formIdx, out _, box))
        {
            return;
        }
        if (needsAlpha)
        {
            var alphas = new VectorBuffer();
            periods.AddShadings(this, res, "/DeviceGray"u8, PdfBuildFunction(res, alpha: true), alphas);
            uint maskId = res.AddGroup(alphas, true, box);
            if (maskId == 0)
            {
                return;
            }
            var gs = new VectorBuffer();
            gs.Append("<< /Type /ExtGState\n"u8);
            gs.Append("/SMask << /Type /Mask /S /Luminosity /G "u8);
            gs.AppendUnsigned(maskId);
            gs.Append(" 0 R >> >>"u8);
            uint gsIdx = res.AddExtgstate(gs);
            body.Append("q\n/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
        }
        body.Append("/Fm"u8);
        body.AppendUnsigned(formIdx);
        body.Append(" Do\n"u8);
        if (needsAlpha)
        {
            body.Append("Q\n"u8);
        }
    }

    private void PdfLinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        PdfResources res = PdfGetResources();
        if (res.InError)
        {
            return;
        }
        if (!FetchColorStops(colorLine) || !PaintHelpers.GiveLength(_colorStopsScratch, colorLine.Extend))
        {
            return;
        }
        PaintHelpers.NormalizeColorLine(_colorStopsScratch.Span, out float mn, out float mx);
        PremultiplyColorStops();
        PaintHelpers.ReduceLinearAnchors(x0, y0, x1, y1, x2, y2, out float lx0, out float ly0, out float lx1, out float ly1);
        float gx0 = lx0 + (mn * (lx1 - lx0));
        float gy0 = ly0 + (mn * (ly1 - ly0));
        float gx1 = lx0 + (mx * (lx1 - lx0));
        float gy1 = ly0 + (mx * (ly1 - ly0));
        if (gx0 == gx1 && gy0 == gy1)
        {
            return;
        }
        PaintExtend extend = colorLine.Extend;
        float unusedR0 = 0, unusedR1 = 0;
        if (extend == PaintExtend.Pad)
        {
            PdfPadColorLine(ref gx0, ref gy0, ref unusedR0, ref gx1, ref gy1, ref unusedR1, radial: false);
        }
        uint funcId = PdfBuildFunction(res, alpha: false);
        ReadOnlySpan<byte> extendStr = extend == PaintExtend.Pad ? "/Extend [true true]\n"u8 : default;
        if (extend is PaintExtend.Repeat or PaintExtend.Reflect)
        {
            GradientSpan span = GradientSpan.Default;
            if (PdfLinearGradientSpan(Sx(gx0), Sy(gy0), Sx(gx1), Sy(gy1), ref span))
            {
                var periods = new GradientPeriods(2, [gx0, gy0, 0f], [gx1, gy1, 0f], span, extend == PaintExtend.Reflect);
                PdfPaintGradientPeriods(res, periods, funcId);
            }
            return;
        }
        var sh = new VectorBuffer();
        sh.Append("<< /ShadingType 2 /ColorSpace /DeviceRGB\n"u8);
        AppendLinearCoords(sh, gx0, gy0, gx1, gy1);
        sh.AppendUnsigned(funcId);
        sh.Append(" 0 R\n"u8);
        sh.Append(extendStr);
        sh.Append(">>"u8);
        uint shIdx = res.AddShading(sh);
        VectorBuffer body = CurrentBody;
        bool needsAlpha = PdfGradientNeedsAlpha(_colorStopsScratch.Span);
        if (needsAlpha)
        {
            uint alphaFuncId = PdfBuildFunction(res, alpha: true);
            var ash = new VectorBuffer();
            ash.Append("<< /ShadingType 2 /ColorSpace /DeviceGray\n"u8);
            AppendLinearCoords(ash, gx0, gy0, gx1, gy1);
            ash.AppendUnsigned(alphaFuncId);
            ash.Append(" 0 R\n"u8);
            ash.Append(extendStr);
            ash.Append(">>"u8);
            uint alphaShId = res.AddObject(ash);
            uint gsIdx = PdfAddGradientSmask(res, alphaShId, Sx(gx0), Sy(gy0));
            body.Append("q\n/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
        }
        body.Append("/SH"u8);
        body.AppendUnsigned(shIdx);
        body.Append(" sh\n"u8);
        if (needsAlpha)
        {
            body.Append("Q\n"u8);
        }
        Painted();
    }

    private void AppendLinearCoords(VectorBuffer sh, float gx0, float gy0, float gx1, float gy1)
    {
        sh.Append("/Coords ["u8);
        sh.AppendNum(Sx(gx0));
        sh.AppendC(' ');
        sh.AppendNum(Sy(gy0));
        sh.AppendC(' ');
        sh.AppendNum(Sx(gx1));
        sh.AppendC(' ');
        sh.AppendNum(Sy(gy1));
        sh.Append("]\n/Function "u8);
    }

    private void AppendRadialCoords(VectorBuffer sh, float gx0, float gy0, float gr0, float gx1, float gy1, float gr1)
    {
        sh.Append("/Coords ["u8);
        sh.AppendNum(Sx(gx0));
        sh.AppendC(' ');
        sh.AppendNum(Sy(gy0));
        sh.AppendC(' ');
        sh.AppendNum(Sx(gr0));
        sh.AppendC(' ');
        sh.AppendNum(Sx(gx1));
        sh.AppendC(' ');
        sh.AppendNum(Sy(gy1));
        sh.AppendC(' ');
        sh.AppendNum(Sx(gr1));
        sh.Append("]\n/Function "u8);
    }

    private bool PdfRadialGradientCircles(PaintExtend extend, ref float x0, ref float y0, ref float r0, ref float x1, ref float y1, ref float r1)
    {
        if (!PaintHelpers.RadialGradientCircles(_colorStopsScratch, extend, ref x0, ref y0, ref r0, ref x1, ref y1, ref r1))
        {
            return false;
        }
        float dx = x1 - x0, dy = y1 - y0;
        if (extend == PaintExtend.Pad && r0 == 0f && r1 > 0f && (dx * dx) + (dy * dy) >= r1 * r1)
        {
            float next = 1f;
            foreach (ColorStop stop in _colorStopsScratch.Span)
            {
                if (stop.Offset > 0f)
                {
                    next = stop.Offset;
                    break;
                }
            }
            float hair = HbFloat.Max(next / 256, 0.02f * _xScaleFactor / r1);
            if (hair < 0.5f)
            {
                if (!PaintHelpers.Cut(_colorStopsScratch, hair, 1f))
                {
                    return false;
                }
                x0 += hair * dx;
                y0 += hair * dy;
                r0 = hair * r1;
            }
        }
        return true;
    }

    private void PdfRadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        PdfResources res = PdfGetResources();
        if (res.InError)
        {
            return;
        }
        if (!FetchColorStops(colorLine) || !PaintHelpers.GiveLength(_colorStopsScratch, colorLine.Extend))
        {
            return;
        }
        PaintHelpers.NormalizeColorLine(_colorStopsScratch.Span, out float mn, out float mx);
        PremultiplyColorStops();
        float gx0 = x0 + (mn * (x1 - x0));
        float gy0 = y0 + (mn * (y1 - y0));
        float gr0 = r0 + (mn * (r1 - r0));
        float gx1 = x0 + (mx * (x1 - x0));
        float gy1 = y0 + (mx * (y1 - y0));
        float gr1 = r0 + (mx * (r1 - r0));
        PaintExtend extend = colorLine.Extend;
        if (!PdfRadialGradientCircles(extend, ref gx0, ref gy0, ref gr0, ref gx1, ref gy1, ref gr1))
        {
            return;
        }
        if (extend == PaintExtend.Pad)
        {
            PdfPadColorLine(ref gx0, ref gy0, ref gr0, ref gx1, ref gy1, ref gr1, radial: true);
        }
        uint funcId = PdfBuildFunction(res, alpha: false);
        ReadOnlySpan<byte> extendStr = extend == PaintExtend.Pad ? "/Extend [true true]\n"u8 : default;
        if (extend is PaintExtend.Repeat or PaintExtend.Reflect)
        {
            GradientSpan span = GradientSpan.Default;
            if (PdfRadialGradientSpan(Sx(gx0), Sy(gy0), Sx(gr0), Sx(gx1), Sy(gy1), Sx(gr1), ref span))
            {
                var periods = new GradientPeriods(3, [gx0, gy0, gr0], [gx1, gy1, gr1], span, extend == PaintExtend.Reflect);
                PdfPaintGradientPeriods(res, periods, funcId);
            }
            return;
        }
        var sh = new VectorBuffer();
        sh.Append("<< /ShadingType 3 /ColorSpace /DeviceRGB\n"u8);
        AppendRadialCoords(sh, gx0, gy0, gr0, gx1, gy1, gr1);
        sh.AppendUnsigned(funcId);
        sh.Append(" 0 R\n"u8);
        sh.Append(extendStr);
        sh.Append(">>"u8);
        uint shIdx = res.AddShading(sh);
        VectorBuffer body = CurrentBody;
        bool needsAlpha = PdfGradientNeedsAlpha(_colorStopsScratch.Span);
        if (needsAlpha)
        {
            uint alphaFuncId = PdfBuildFunction(res, alpha: true);
            var ash = new VectorBuffer();
            ash.Append("<< /ShadingType 3 /ColorSpace /DeviceGray\n"u8);
            AppendRadialCoords(ash, gx0, gy0, gr0, gx1, gy1, gr1);
            ash.AppendUnsigned(alphaFuncId);
            ash.Append(" 0 R\n"u8);
            ash.Append(extendStr);
            ash.Append(">>"u8);
            uint alphaShId = res.AddObject(ash);
            float cx = gr1 >= gr0 ? gx1 : gx0;
            float cy = gr1 >= gr0 ? gy1 : gy0;
            uint gsIdx = PdfAddGradientSmask(res, alphaShId, Sx(cx), Sy(cy));
            body.Append("q\n/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
        }
        body.Append("/SH"u8);
        body.AppendUnsigned(shIdx);
        body.Append(" sh\n"u8);
        if (needsAlpha)
        {
            body.Append("Q\n"u8);
        }
        Painted();
    }

    private static void PdfEncodeU16(VectorBuffer buf, ushort v)
    {
        buf.AppendC((byte)(v >> 8));
        buf.AppendC((byte)(v & 0xFF));
    }

    private static void PdfEncodeCoord(VectorBuffer buf, float val, float lo, float hi)
    {
        float t = (val - lo) / (hi - lo);
        t = HbFloat.Clamp(t, 0f, 1f);
        PdfEncodeU16(buf, (ushort)(uint)((t * 65535f) + 0.5f));
    }

    private static void PdfEncodePoint(VectorBuffer buf, float x, float y, float xlo, float xhi, float ylo, float yhi)
    {
        PdfEncodeCoord(buf, x, xlo, xhi);
        PdfEncodeCoord(buf, y, ylo, yhi);
    }

    private static void PdfAddSweepPatch(VectorBuffer mesh, VectorBuffer? alphaMesh, float cx, float cy, float r,
        float xlo, float xhi, float ylo, float yhi, float a0, Color c0In, float a1, Color c1In)
    {
        const float MaxSector = MathF.PI / 2f;
        int numSplits = (int)MathF.Ceiling(MathF.Abs(a1 - a0) / MaxSector);
        if (numSplits < 1)
        {
            numSplits = 1;
        }
        Span<float> pts = stackalloc float[24];
        for (int s = 0; s < numSplits; s++)
        {
            float k0 = (float)s / numSplits;
            float k1 = (float)(s + 1) / numSplits;
            float sa0 = a0 + (k0 * (a1 - a0));
            float sa1 = a0 + (k1 * (a1 - a0));
            Color sc0 = PaintHelpers.Lerp(c0In, c1In, k0);
            Color sc1 = PaintHelpers.Lerp(c0In, c1In, k1);
            float da = sa1 - sa0;
            float kappa = 4f / 3f * MathF.Tan(da / 4f);
            float cos0 = MathF.Cos(sa0), sin0 = MathF.Sin(sa0);
            float cos1 = MathF.Cos(sa1), sin1 = MathF.Sin(sa1);
            float p0x = cx, p0y = cy;
            float p3x = cx + (r * cos0), p3y = cy + (r * sin0);
            float p6x = cx + (r * cos1), p6y = cy + (r * sin1);
            float p9x = cx, p9y = cy;
            pts[0] = p0x;
            pts[1] = p0y;
            pts[2] = p0x + ((p3x - p0x) / 3f);
            pts[3] = p0y + ((p3y - p0y) / 3f);
            pts[4] = p0x + (2f * (p3x - p0x) / 3f);
            pts[5] = p0y + (2f * (p3y - p0y) / 3f);
            pts[6] = p3x;
            pts[7] = p3y;
            pts[8] = p3x + (kappa * r * -sin0);
            pts[9] = p3y + (kappa * r * cos0);
            pts[10] = p6x - (kappa * r * -sin1);
            pts[11] = p6y - (kappa * r * cos1);
            pts[12] = p6x;
            pts[13] = p6y;
            pts[14] = p6x + ((p9x - p6x) / 3f);
            pts[15] = p6y + ((p9y - p6y) / 3f);
            pts[16] = p6x + (2f * (p9x - p6x) / 3f);
            pts[17] = p6y + (2f * (p9y - p6y) / 3f);
            pts[18] = p9x;
            pts[19] = p9y;
            pts[20] = cx;
            pts[21] = cy;
            pts[22] = cx;
            pts[23] = cy;
            mesh.AppendC(0);
            for (int i = 0; i < 24; i += 2)
            {
                PdfEncodePoint(mesh, pts[i], pts[i + 1], xlo, xhi, ylo, yhi);
            }
            AppendRgb(mesh, sc0);
            AppendRgb(mesh, sc0);
            AppendRgb(mesh, sc1);
            AppendRgb(mesh, sc1);
            if (alphaMesh is not null)
            {
                alphaMesh.AppendC(0);
                for (int i = 0; i < 24; i += 2)
                {
                    PdfEncodePoint(alphaMesh, pts[i], pts[i + 1], xlo, xhi, ylo, yhi);
                }
                alphaMesh.AppendC(sc0.Alpha);
                alphaMesh.AppendC(sc0.Alpha);
                alphaMesh.AppendC(sc1.Alpha);
                alphaMesh.AppendC(sc1.Alpha);
            }
        }

        static void AppendRgb(VectorBuffer buf, Color c)
        {
            buf.AppendC(c.Red);
            buf.AppendC(c.Green);
            buf.AppendC(c.Blue);
        }
    }

    private readonly struct PdfSweepSink(VectorBuffer mesh, VectorBuffer? alphaMesh, float cx, float cy, float r,
        float xlo, float xhi, float ylo, float yhi) : PaintHelpers.ISweepTileSink
    {
        public void Patch(float a0, Color c0, float a1, Color c1)
        {
            if (mesh.InError || (alphaMesh is not null && alphaMesh.InError))
            {
                return;
            }
            PdfAddSweepPatch(mesh, alphaMesh, cx, cy, r, xlo, xhi, ylo, yhi, a0, c0, a1, c1);
        }
    }

    private void PdfSweepGradient(ColorLine colorLine, float cx, float cy, float startAngle, float endAngle)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        PdfResources res = PdfGetResources();
        if (res.InError)
        {
            return;
        }
        if (!FetchColorStops(colorLine))
        {
            return;
        }
        PaintHelpers.Sort(_colorStopsScratch.Span);
        PaintExtend extend = colorLine.Extend;
        {
            Span<ColorStop> s = _colorStopsScratch.Span;
            PremultiplySweepColorStops(extend, (s[^1].Offset - s[0].Offset) * (endAngle - startAngle));
        }
        float scx = Sx(cx), scy = Sy(cy);
        float r = SweepRadius(scx, scy, 32767f);
        if (r <= 0f)
        {
            return;
        }
        float xlo = MathF.Floor(scx - r - 1), xhi = MathF.Ceiling(scx + r + 1);
        float ylo = MathF.Floor(scy - r - 1), yhi = MathF.Ceiling(scy + r + 1);
        bool needsAlpha = PdfGradientNeedsAlpha(_colorStopsScratch.Span);
        var mesh = new VectorBuffer(256);
        var alphaMesh = new VectorBuffer(needsAlpha ? 256 : 0);
        var sink = new PdfSweepSink(mesh, needsAlpha ? alphaMesh : null, scx, scy, r, xlo, xhi, ylo, yhi);
        PaintHelpers.SweepGradientTiles(_colorStopsScratch.Span, extend, startAngle, endAngle, ref sink);
        if (mesh.Length == 0)
        {
            return;
        }
        uint BuildMeshShading(VectorBuffer m, ReadOnlySpan<byte> cs, ReadOnlySpan<byte> decodeSuffix)
        {
            var sh = new VectorBuffer();
            sh.Append("<< /ShadingType 6 /ColorSpace /"u8);
            sh.Append(cs);
            sh.Append("\n/BitsPerCoordinate 16 /BitsPerComponent 8 /BitsPerFlag 8\n"u8);
            sh.Append("/Decode ["u8);
            sh.AppendNum(xlo, 2);
            sh.AppendC(' ');
            sh.AppendNum(xhi, 2);
            sh.AppendC(' ');
            sh.AppendNum(ylo, 2);
            sh.AppendC(' ');
            sh.AppendNum(yhi, 2);
            sh.Append(decodeSuffix);
            sh.Append("]\n/Length "u8);
            sh.AppendUnsigned((uint)m.Length);
            sh.Append(" >>\nstream\n"u8);
            sh.Append(m);
            sh.Append("\nendstream"u8);
            return res.AddObject(sh);
        }
        uint shObjId = BuildMeshShading(mesh, "DeviceRGB"u8, " 0 1 0 1 0 1"u8);
        uint shIdx = res.AddShadingById(shObjId);
        VectorBuffer body = CurrentBody;
        bool masked = needsAlpha && alphaMesh.Length != 0;
        if (masked)
        {
            uint alphaShId = BuildMeshShading(alphaMesh, "DeviceGray"u8, " 0 1"u8);
            uint gsIdx = res.AddExtgstateSmask(alphaShId, xlo, ylo, xhi - xlo, yhi - ylo, Precision);
            body.Append("q\n/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
        }
        body.Append("/SH"u8);
        body.AppendUnsigned(shIdx);
        body.Append(" sh\n"u8);
        if (masked)
        {
            body.Append("Q\n"u8);
        }
        Painted();
    }

    private static ReadOnlySpan<byte> PdfBlendModeName(CompositeMode mode) => mode switch
    {
        CompositeMode.Multiply => "Multiply"u8,
        CompositeMode.Screen => "Screen"u8,
        CompositeMode.Overlay => "Overlay"u8,
        CompositeMode.Darken => "Darken"u8,
        CompositeMode.Lighten => "Lighten"u8,
        CompositeMode.ColorDodge => "ColorDodge"u8,
        CompositeMode.ColorBurn => "ColorBurn"u8,
        CompositeMode.HardLight => "HardLight"u8,
        CompositeMode.SoftLight => "SoftLight"u8,
        CompositeMode.Difference => "Difference"u8,
        CompositeMode.Exclusion => "Exclusion"u8,
        CompositeMode.HslHue => "Hue"u8,
        CompositeMode.HslSaturation => "Saturation"u8,
        CompositeMode.HslColor => "Color"u8,
        CompositeMode.HslLuminosity => "Luminosity"u8,
        CompositeMode.Plus => "Screen"u8,
        _ => default,
    };

    /// <summary><c>hb_pdf_form_t</c>.</summary>
    private struct PdfForm
    {
        public uint Idx;
        public uint ObjId;
        public HbExtents Box;

        public static PdfForm None => new() { Box = HbExtents.Void };
    }

    private static bool PdfAddForm(PdfResources res, VectorBuffer group, in VectorBounds bounds, in PaintTransform ctm, ref PdfForm form)
    {
        if (group.Length == 0)
        {
            return true;
        }
        BoxAround(bounds, ctm, ref form.Box);
        if (group.InError || !res.AddFormGroup(group, out form.Idx, out form.ObjId, form.Box))
        {
            res.Overflowed = true;
            return false;
        }
        return true;
    }

    private enum PdfMask
    {
        None,
        In,
        Out,
    }

    private static void PdfPaintForm(PdfResources res, VectorBuffer body, in PdfForm form, ReadOnlySpan<byte> bm = default,
        PdfMask mask = PdfMask.None, PdfForm other = default)
    {
        if (form.ObjId == 0)
        {
            return;
        }
        if (mask != PdfMask.None && other.ObjId == 0)
        {
            if (mask == PdfMask.In)
            {
                return;
            }
            mask = PdfMask.None;
        }
        body.Append("q\n"u8);
        if (!bm.IsEmpty || mask != PdfMask.None)
        {
            uint gsIdx = res.AddExtgstateGroup(bm, mask != PdfMask.None ? other.ObjId : 0, mask == PdfMask.Out, form.Box);
            body.Append("/GS"u8);
            body.AppendUnsigned(gsIdx);
            body.Append(" gs\n"u8);
        }
        body.Append("/Fm"u8);
        body.AppendUnsigned(form.Idx);
        body.Append(" Do\nQ\n"u8);
    }

    private void PdfComposite(PdfResources res, VectorPaintGroup group, CompositeMode mode)
    {
        VectorPaintGroup dst = CurrentGroup;
        PdfForm src = PdfForm.None;
        if (mode != CompositeMode.Clear && !PdfAddForm(res, group, group.Bounds, CurrentCtm, ref src))
        {
            return;
        }
        var opening = new VectorBuffer();
        uint nScopes = CloseScopes("Q\n"u8, opening);
        if (dst.InError)
        {
            return;
        }
        if (nScopes != 0 && src.ObjId != 0)
        {
            var under = new VectorBuffer();
            under.Append(opening);
            under.Append("/Fm"u8);
            under.AppendUnsigned(src.Idx);
            under.Append(" Do\n"u8);
            for (uint i = 0; i < nScopes; i++)
            {
                under.Append("Q\n"u8);
            }
            src = PdfForm.None;
            if (!PdfAddForm(res, under, group.Bounds, GroupCtm, ref src))
            {
                return;
            }
        }
        VectorPaintGroup backdropGroup = dst.MoveOut();
        dst.Referred = 0;
        dst.Blended = false;
        dst.Bounds.Union(group.Bounds);
        PdfForm backdrop = PdfForm.None;
        if (mode != CompositeMode.Clear && mode != CompositeMode.Src &&
            !PdfAddForm(res, backdropGroup, backdropGroup.Bounds, GroupCtm, ref backdrop))
        {
            return;
        }
        ulong s = group.Work, d = backdropGroup.Work;
        switch (mode)
        {
            case CompositeMode.Src:
                PdfPaintForm(res, dst, src);
                dst.Referred = s;
                break;
            case CompositeMode.DestOver:
                PdfPaintForm(res, dst, src);
                PdfPaintForm(res, dst, backdrop);
                dst.Referred = s + d;
                break;
            case CompositeMode.SrcIn:
                PdfPaintForm(res, dst, src, default, PdfMask.In, backdrop);
                dst.Referred = s + d;
                break;
            case CompositeMode.DestIn:
                PdfPaintForm(res, dst, backdrop, default, PdfMask.In, src);
                dst.Referred = s + d;
                break;
            case CompositeMode.SrcOut:
                PdfPaintForm(res, dst, src, default, PdfMask.Out, backdrop);
                dst.Referred = s + d;
                break;
            case CompositeMode.DestOut:
                PdfPaintForm(res, dst, backdrop, default, PdfMask.Out, src);
                dst.Referred = s + d;
                break;
            case CompositeMode.SrcAtop:
                PdfPaintForm(res, dst, backdrop);
                PdfPaintForm(res, dst, src, default, PdfMask.In, backdrop);
                dst.Referred = s + (2 * d);
                break;
            case CompositeMode.DestAtop:
                PdfPaintForm(res, dst, src);
                PdfPaintForm(res, dst, backdrop, default, PdfMask.In, src);
                dst.Referred = (2 * s) + d;
                break;
            case CompositeMode.Xor:
                PdfPaintForm(res, dst, backdrop, default, PdfMask.Out, src);
                PdfPaintForm(res, dst, src, "Screen"u8, PdfMask.Out, backdrop);
                dst.Referred = 2 * (s + d);
                dst.Blended = true;
                break;
            default:
                break;
        }
        ReopenScopes(opening);
    }

    private void PdfPopGroup(CompositeMode mode)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (_groupStack.Count < 2)
        {
            return;
        }
        while (ScopeClosed())
        {
            CurrentBody.Append("Q\n"u8);
        }
        VectorPaintGroup group = _groupStack[^1];
        _groupStack.RemoveAt(_groupStack.Count - 1);
        VectorPaintGroup body = CurrentGroup;
        if (mode == CompositeMode.Dest)
        {
            return;
        }
        if ((uint)mode > (uint)CompositeMode.HslLuminosity)
        {
            mode = CompositeMode.SrcOver;
        }
        if (mode is CompositeMode.SrcAtop or CompositeMode.DestAtop or CompositeMode.Xor && !Affords((2 * group.Work) + body.Work))
        {
            mode = mode == CompositeMode.DestAtop ? CompositeMode.DestOver : CompositeMode.SrcOver;
        }
        PdfResources res = PdfGetResources();
        ReadOnlySpan<byte> bm = PdfBlendModeName(mode);
        if (bm.IsEmpty && mode != CompositeMode.SrcOver)
        {
            PdfComposite(res, group, mode);
            return;
        }
        PdfForm form = PdfForm.None;
        if (!PdfAddForm(res, group, group.Bounds, CurrentCtm, ref form))
        {
            return;
        }
        PdfPaintForm(res, body, form, bm);
        body.Bounds.Union(group.Bounds);
        if (form.ObjId != 0)
        {
            body.Referred += group.Work;
        }
        if (!bm.IsEmpty)
        {
            body.Blended = true;
        }
    }

    private byte[]? RenderPdf()
    {
        if (!_hasExtents)
        {
            return null;
        }
        if (_groupStack.Count == 0 || _groupStack[0].Length == 0)
        {
            if (!EnsureInitialized())
            {
                return null;
            }
        }
        PdfResources res = PdfGetResources();
        if (res.InError)
        {
            return null;
        }
        if (_groupStack[0].InError)
        {
            return null;
        }
        VectorPaintGroup root = _groupStack[0];
        var isolated = new VectorBuffer();
        if (root.Blended)
        {
            PdfForm form = PdfForm.None;
            if (!PdfAddForm(res, root, root.Bounds, PaintTransform.Identity, ref form))
            {
                return null;
            }
            PdfPaintForm(res, isolated, form);
            if (isolated.InError)
            {
                return null;
            }
        }
        VectorBuffer content = isolated.Length != 0 ? isolated : root;
        float ex = _extents.X, ey = _extents.Y, ew = _extents.Width, eh = _extents.Height;
        var bgPrefix = new VectorBuffer();
        if (_background.Alpha != 0)
        {
            float a = _background.Alpha / 255f;
            bool scoped = false;
            if (a < 1f - (1f / 512f))
            {
                bgPrefix.Append("q\n"u8);
                scoped = true;
                uint gsIdx = res.AddExtgstateAlpha(a);
                bgPrefix.Append("/GS"u8);
                bgPrefix.AppendUnsigned(gsIdx);
                bgPrefix.Append(" gs\n"u8);
            }
            PdfAppendRgb(bgPrefix, _background);
            bgPrefix.AppendNum(ex);
            bgPrefix.AppendC(' ');
            bgPrefix.AppendNum(ey);
            bgPrefix.AppendC(' ');
            bgPrefix.AppendNum(ew);
            bgPrefix.AppendC(' ');
            bgPrefix.AppendNum(eh);
            bgPrefix.Append(" re f\n"u8);
            if (scoped)
            {
                bgPrefix.Append("Q\n"u8);
            }
        }
        if (res.InError)
        {
            return null;
        }
        var resDict = new VectorBuffer();
        if (res.ExtgstateDict.Length != 0 || res.ShadingDict.Length != 0 || res.XobjectDict.Length != 0)
        {
            resDict.Append(" <<"u8);
            if (res.ExtgstateDict.Length != 0)
            {
                resDict.Append(" /ExtGState << "u8);
                resDict.Append(res.ExtgstateDict);
                resDict.Append(">>"u8);
            }
            if (res.ShadingDict.Length != 0)
            {
                resDict.Append(" /Shading << "u8);
                resDict.Append(res.ShadingDict);
                resDict.Append(">>"u8);
            }
            if (res.XobjectDict.Length != 0)
            {
                resDict.Append(" /XObject << "u8);
                resDict.Append(res.XobjectDict);
                resDict.Append(">>"u8);
            }
            resDict.Append(" >>"u8);
        }
        if (res.ResourcesObjId != 0)
        {
            VectorBuffer obj = res.Objects[(int)res.ResourcesObjId - 5];
            obj.Clear();
            obj.Append(resDict);
        }
        if (resDict.InError || res.InError)
        {
            return null;
        }
        int numExtra = res.Objects.Count;
        int totalObjects = 4 + numExtra;
        var output = new VectorBuffer(content.Length + (numExtra * 128) + 1024);
        uint[] offsets = new uint[totalObjects];
        output.Append(VectorInternal.PdfHeader);
        offsets[0] = (uint)output.Length;
        output.Append("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n"u8);
        offsets[1] = (uint)output.Length;
        output.Append("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n"u8);
        offsets[2] = (uint)output.Length;
        output.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox ["u8);
        output.AppendNum(ex);
        output.AppendC(' ');
        output.AppendNum(ey);
        output.AppendC(' ');
        output.AppendNum(ex + ew);
        output.AppendC(' ');
        output.AppendNum(ey + eh);
        output.Append("]\n/Contents 4 0 R"u8);
        if (resDict.Length != 0)
        {
            output.Append("\n/Resources"u8);
            output.Append(resDict);
        }
        output.Append(" >>\nendobj\n"u8);
        uint streamLen = (uint)(bgPrefix.Length + content.Length);
        offsets[3] = (uint)output.Length;
        output.Append("4 0 obj\n<< /Length "u8);
        output.AppendUnsigned(streamLen);
        output.Append(" >>\nstream\n"u8);
        output.Append(bgPrefix);
        output.Append(content);
        output.Append("endstream\nendobj\n"u8);
        for (int i = 0; i < numExtra; i++)
        {
            offsets[4 + i] = (uint)output.Length;
            output.AppendUnsigned(5 + (uint)i);
            output.Append(" 0 obj\n"u8);
            output.Append(res.Objects[i]);
            output.Append("\nendobj\n"u8);
        }
        uint xrefOffset = (uint)output.Length;
        VectorInternal.AppendXref(output, offsets, xrefOffset);
        return output.InError ? null : output.ToArray();
    }
}

/// <summary>
/// zlib's <c>compress2 (…, Z_BEST_SPEED)</c> through <see cref="ZLibStream"/>. The stream decodes to the
/// same bytes, but the compressed bytes differ from zlib's (the runtime ships zlib-ng).
/// </summary>
internal static class ZlibDeflate
{
    public static byte[] Compress(ReadOnlySpan<byte> data)
    {
        var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            z.Write(data);
        }
        return ms.ToArray();
    }
}
