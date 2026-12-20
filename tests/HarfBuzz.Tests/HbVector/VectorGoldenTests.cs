using System.Globalization;
using System.IO.Compression;
using System.Text;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>
/// Port of HarfBuzz's <c>test/vector</c> golden suite (<c>data/tests/basic.tests</c> and
/// <c>varc.tests</c>): replays <c>util/hb-vector</c> (<c>vector-output.hh</c>) and compares the
/// output with the upstream expected files.
/// </summary>
public sealed class VectorGoldenTests
{
    private static string VectorData => Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test", "vector", "data");

    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (string suite in new[] { "basic", "varc" })
        {
            string[] lines = File.ReadAllLines(Path.Combine(VectorData, "tests", suite + ".tests"));
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i].Trim();
                if (l.Length != 0 && !l.StartsWith('#'))
                {
                    data.Add(suite, i);
                }
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesExpected(string suite, int line)
    {
        string testsDir = Path.Combine(VectorData, "tests");
        string[] fields = File.ReadAllLines(Path.Combine(testsDir, suite + ".tests"))[line].Trim().Split(';', 4);
        string fontPath = Path.GetFullPath(Path.Combine(testsDir, fields[0]));
        string expectedPath = Path.GetFullPath(Path.Combine(testsDir, fields[3]));
        VectorFormat format = expectedPath.EndsWith(".pdf", StringComparison.Ordinal) ? VectorFormat.Pdf : VectorFormat.Svg;
        byte[] actual = HbVectorTool.Run(File.ReadAllBytes(fontPath), fields[1], fields[2], format);
        byte[] expected = File.ReadAllBytes(expectedPath);
        // Every expected file is reproduced byte for byte (the suite's images are too small to be
        // deflated, see PdfComparable).
        Assert.Equal(Encoding.Latin1.GetString(expected), Encoding.Latin1.GetString(actual));
    }

    /// <summary>
    /// PDF image streams are deflated with zlib's <c>compress2 (Z_BEST_SPEED)</c> upstream; the
    /// runtime's deflater (zlib-ng) emits different bytes for the same data, which also changes the
    /// <c>/Length</c> entries and the xref offsets. Inflate every <c>/FlateDecode</c> stream that is not
    /// a raw PNG predictor stream and drop the lengths and the xref table; everything else must match.
    /// </summary>
    internal static string PdfComparable(byte[] pdf)
    {
        var sb = new StringBuilder();
        int pos = 0;
        ReadOnlySpan<byte> streamKw = "stream\n"u8, endKw = "endstream"u8;
        while (true)
        {
            int s = pdf.AsSpan(pos).IndexOf(streamKw);
            if (s < 0)
            {
                sb.Append(Latin1(pdf.AsSpan(pos)));
                break;
            }
            int start = pos + s + streamKw.Length;
            string header = Latin1(pdf.AsSpan(pos, s + streamKw.Length));
            int dict = header.LastIndexOf(" obj\n", StringComparison.Ordinal);
            string dictText = dict >= 0 ? header[dict..] : header;
            int lenAt = dictText.IndexOf("/Length ", StringComparison.Ordinal);
            int length = 0;
            if (lenAt >= 0)
            {
                int e = lenAt + 8;
                while (e < dictText.Length && char.IsAsciiDigit(dictText[e]))
                {
                    e++;
                }
                length = int.Parse(dictText.AsSpan(lenAt + 8, e - lenAt - 8), CultureInfo.InvariantCulture);
            }
            bool inflate = dictText.Contains("/FlateDecode", StringComparison.Ordinal) && !dictText.Contains("/Predictor", StringComparison.Ordinal);
            sb.Append(System.Text.RegularExpressions.Regex.Replace(header, "/Length [0-9]+", "/Length _"));
            ReadOnlySpan<byte> body = pdf.AsSpan(start, length);
            if (inflate)
            {
                using var z = new ZLibStream(new MemoryStream(body.ToArray()), CompressionMode.Decompress);
                var ms = new MemoryStream();
                z.CopyTo(ms);
                sb.Append("<inflated>").Append(Convert.ToHexString(ms.ToArray()));
            }
            else
            {
                sb.Append(Latin1(body));
            }
            pos = start + length;
            int end = pdf.AsSpan(pos).IndexOf(endKw);
            sb.Append(Latin1(pdf.AsSpan(pos, end + endKw.Length)));
            pos += end + endKw.Length;
        }
        string text = sb.ToString();
        int xref = text.LastIndexOf("xref\n", StringComparison.Ordinal);
        return xref >= 0 ? text[..xref] : text;
    }

    private static string Latin1(ReadOnlySpan<byte> b) => Encoding.Latin1.GetString(b);
}

/// <summary>The parts of <c>util/hb-vector</c> (font, shape and view options; <c>vector-output.hh</c>) the suite uses.</summary>
internal static class HbVectorTool
{
    private const int SubpixelBits = 6;
    private const int Margin = 16;

    private readonly record struct GlyphInstance(uint Gid, float X, float Y);

    private sealed class Line
    {
        public float AdvanceX, AdvanceY;
        public readonly List<GlyphInstance> Glyphs = [];
    }

    private static Color ParseColor(string s)
    {
        s = s.TrimStart('#');
        byte P(int i) => byte.Parse(s.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromRgba(P(0), P(1), P(2), s.Length >= 8 ? P(3) : (byte)255);
    }

    public static byte[] Run(byte[] fontData, string options, string unicodes, VectorFormat format)
    {
        var face = new Face(fontData);
        double fontSize = face.Upem;
        Direction direction = Direction.Invalid;
        var variations = new List<Variation>();
        bool logical = false, ink = false, forcePaint = false, showExtents = false;
        Color foreground = Color.FromRgba(0, 0, 0, 255);
        Color background = Color.FromRgba(255, 255, 255, 255);
        foreach (string opt in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = opt.Split('=', 2);
            switch (kv[0])
            {
                case "--font-size":
                    fontSize = kv[1] == "upem" ? face.Upem : double.Parse(kv[1], CultureInfo.InvariantCulture);
                    break;
                case "--direction":
                    direction = kv[1] == "ttb" ? Direction.TopToBottom : throw new NotSupportedException(opt);
                    break;
                case "--variations":
                    foreach (string v in kv[1].Split(','))
                    {
                        Assert.True(Variation.TryParse(v, out Variation variation));
                        variations.Add(variation);
                    }
                    break;
                case "--logical":
                    logical = true;
                    break;
                case "--paint":
                    forcePaint = true;
                    break;
                case "--show-extents":
                    showExtents = true;
                    break;
                case "--foreground":
                    foreground = ParseColor(kv[1]);
                    break;
                case "--background":
                    background = ParseColor(kv[1]);
                    break;
                default:
                    throw new NotSupportedException(opt);
            }
        }
        var font = new Font(face);
        int scale = (int)Math.ScaleB((float)fontSize, SubpixelBits);
        font.SetScale(scale, scale);
        font.SetVariations(variations.ToArray());

        string text = string.Concat(unicodes.Split(',').Select(u => char.ConvertFromUtf32(int.Parse(u.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))));
        var lines = new List<Line>();
        Direction lineDirection = Direction.Invalid;
        foreach (string lineText in text.Split('\n'))
        {
            var buffer = new Buffer();
            buffer.AddString(lineText);
            buffer.Direction = direction;
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
            var line = new Line();
            if (lineDirection == Direction.Invalid)
            {
                lineDirection = buffer.Direction;
            }
            int penX = 0, penY = 0;
            Span<GlyphInfo> infos = buffer.GlyphInfos;
            Span<GlyphPosition> positions = buffer.GlyphPositions;
            for (int i = 0; i < infos.Length; i++)
            {
                line.Glyphs.Add(new GlyphInstance(infos[i].Codepoint, penX + positions[i].XOffset, penY + positions[i].YOffset));
                penX += positions[i].XAdvance;
                penY += positions[i].YAdvance;
            }
            line.AdvanceX = penX;
            line.AdvanceY = penY;
            lines.Add(line);
        }
        Direction dir = lineDirection == Direction.Invalid ? Direction.LeftToRight : lineDirection;
        bool vertical = dir.IsVertical();
        float fscale = MathF.ScaleB(1f, SubpixelBits);
        FontExtents fext = font.GetExtentsForDirection(dir);
        float asc = fext.Ascender, desc = fext.Descender, gap = fext.LineGap;
        float step = MathF.Abs(asc - desc + gap);
        if (!(step > 0f))
        {
            step = fscale;
        }

        // compute_extents.
        bool includeLogical = logical || !ink, includeInk = ink || !logical;
        bool valid = false;
        float x1 = 0, y1 = 0, x2 = 0, y2 = 0;
        void IncludePoint(float x, float y)
        {
            if (!valid)
            {
                x1 = x2 = x;
                y1 = y2 = y;
                valid = true;
                return;
            }
            x1 = HbMin(x1, x);
            y1 = HbMin(y1, y);
            x2 = HbMax(x2, x);
            y2 = HbMax(y2, y);
        }
        for (int li = 0; li < lines.Count; li++)
        {
            float offX = vertical ? -(step * li) : 0f;
            float offY = vertical ? 0f : -(step * li);
            Line line = lines[li];
            if (includeLogical)
            {
                float logMin = HbMin(desc, asc), logMax = HbMax(desc, asc);
                if (vertical)
                {
                    IncludePoint(offX + logMin, HbMin(0f, line.AdvanceY));
                    IncludePoint(offX + logMax, HbMax(0f, line.AdvanceY));
                }
                else
                {
                    IncludePoint(HbMin(0f, line.AdvanceX), offY + logMin);
                    IncludePoint(HbMax(0f, line.AdvanceX), offY + logMax);
                }
            }
            if (includeInk)
            {
                foreach (GlyphInstance g in line.Glyphs)
                {
                    if (!font.TryGetGlyphExtents(g.Gid, out GlyphExtents ge))
                    {
                        continue;
                    }
                    float xa = g.X + offX + ge.XBearing;
                    float ya = g.Y + offY + ge.YBearing;
                    IncludePoint(xa, ya);
                    IncludePoint(xa + ge.Width, ya + ge.Height);
                }
            }
        }
        VectorExtents extents;
        if (!valid)
        {
            extents = new VectorExtents(0, 0, 1, 1);
        }
        else
        {
            if (x2 <= x1)
            {
                x2 = x1 + 1;
            }
            if (y2 <= y1)
            {
                y2 = y1 + 1;
            }
            x1 -= Margin * fscale;
            y1 -= Margin * fscale;
            x2 += Margin * fscale;
            y2 += Margin * fscale;
            extents = new VectorExtents(x1, y1, x2 - x1, y2 - y1);
        }

        VectorDraw draw = VectorDraw.CreateOrFail(format)!;
        VectorPaint paint = VectorPaint.CreateOrFail(format)!;
        draw.SetScaleFactor(fscale, fscale);
        draw.SetExtents(extents);
        draw.Precision = 2;
        draw.Foreground = foreground;
        draw.Background = background;
        paint.SetScaleFactor(fscale, fscale);
        paint.SetExtents(extents);
        paint.Foreground = foreground;
        paint.Background = background;
        paint.Palette = 0;
        paint.ClearCustomPaletteColors();
        paint.Precision = 2;

        bool fontHasColor = OtColor.HasPaint(face) || OtColor.HasLayers(face) || OtColor.HasPng(face);
        bool usePaint = forcePaint || fontHasColor;
        bool hadDraw = false, hadPaint = false;
        float strokeWidth = 1f * fscale;
        for (int li = 0; li < lines.Count; li++)
        {
            float offX = vertical ? -(step * li) : 0f;
            float offY = vertical ? 0f : -(step * li);
            foreach (GlyphInstance g in lines[li].Glyphs)
            {
                float penX = g.X + offX, penY = g.Y + offY;
                if (usePaint)
                {
                    paint.SetTransform(1f, 0f, 0f, 1f, penX, penY);
                    paint.PaintGlyph(font, g.Gid, VectorExtentsMode.None);
                    hadPaint = true;
                    if (showExtents && font.TryGetGlyphExtents(g.Gid, out GlyphExtents ge))
                    {
                        IGlyphOutlineSink? sink = paint.PushClipPathStart();
                        if (sink is not null)
                        {
                            EmitOverlay(sink, ge, penX, penY, strokeWidth);
                            paint.PushClipPathEnd();
                            paint.Color(true, Color.FromRgba(0, 0, 0, 255));
                            paint.PopClip();
                        }
                    }
                }
                else
                {
                    draw.SetTransform(1f, 0f, 0f, 1f, penX, penY);
                    draw.DrawGlyph(font, g.Gid, VectorExtentsMode.None);
                    hadDraw = true;
                    if (showExtents && font.TryGetGlyphExtents(g.Gid, out GlyphExtents ge))
                    {
                        EmitOverlay(draw, ge, 0f, 0f, strokeWidth);
                    }
                }
            }
        }
        byte[]? blob = hadPaint ? paint.Render() : hadDraw ? draw.Render() : null;
        return blob ?? [];
    }

    private static void EmitOverlay(IGlyphOutlineSink sink, in GlyphExtents ge, float penX, float penY, float strokeWidth)
    {
        if (ge.Width != 0 || ge.Height != 0)
        {
            float half = 0.5f * strokeWidth;
            float sx = MathF.CopySign(half, ge.Width != 0 ? ge.Width : 1f);
            float sy = MathF.CopySign(half, ge.Height != 0 ? ge.Height : 1f);
            DrawShapes.Rectangle(ref sink, penX + ge.XBearing - sx, penY + ge.YBearing - sy, ge.Width + (2 * sx), ge.Height + (2 * sy), strokeWidth);
        }
        DrawShapes.Circle(ref sink, penX, penY, 2f * strokeWidth, float.NaN);
    }

    private static float HbMin(float a, float b) => a <= b ? a : b;

    private static float HbMax(float a, float b) => a >= b ? a : b;
}
