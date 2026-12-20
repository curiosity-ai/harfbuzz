// Port of hb-vector-paint-svg.cc: the SVG paint funcs and document of hb_vector_paint_t.
namespace HarfBuzz.Vector;

public sealed partial class VectorPaint
{
    /// <summary><c>HB_VECTOR_SVG_BLEND_PLUS</c>.</summary>
    private static ReadOnlySpan<byte> SvgBlendPlus => "screen;mix-blend-mode:plus-lighter"u8;

    private static ReadOnlySpan<byte> SvgExtendModeStr(PaintExtend ext) => ext switch
    {
        PaintExtend.Repeat => "repeat"u8,
        PaintExtend.Reflect => "reflect"u8,
        _ => "pad"u8,
    };

    private static uint SvgGradientPrecision(VectorBuffer buf, PaintExtend extend) =>
        extend is PaintExtend.Repeat or PaintExtend.Reflect ? buf.ScalePrecision : buf.Precision;

    private static void SvgEmitColorStops(VectorBuffer buf, ReadOnlySpan<ColorStop> stops)
    {
        foreach (ColorStop s in stops)
        {
            Color c = s.Color;
            buf.Append("<stop offset=\""u8);
            buf.AppendNum(s.Offset, 4);
            buf.Append("\" stop-color=\"rgb("u8);
            buf.AppendUnsigned(c.Red);
            buf.AppendC(',');
            buf.AppendUnsigned(c.Green);
            buf.AppendC(',');
            buf.AppendUnsigned(c.Blue);
            buf.Append(")\""u8);
            if (c.Alpha != 255)
            {
                buf.Append(" stop-opacity=\""u8);
                buf.AppendNum(c.Alpha / 255f, 4);
                buf.AppendC('"');
            }
            buf.Append("/>\n"u8);
        }
    }

    /// <summary><c>hb_vector_svg_composite_mode_str</c>: the mix-blend-mode, or empty if the mode takes more.</summary>
    private static ReadOnlySpan<byte> SvgCompositeModeStr(CompositeMode mode) => mode switch
    {
        CompositeMode.Plus => SvgBlendPlus,
        CompositeMode.SrcOver => "normal"u8,
        CompositeMode.Screen => "screen"u8,
        CompositeMode.Overlay => "overlay"u8,
        CompositeMode.Darken => "darken"u8,
        CompositeMode.Lighten => "lighten"u8,
        CompositeMode.ColorDodge => "color-dodge"u8,
        CompositeMode.ColorBurn => "color-burn"u8,
        CompositeMode.HardLight => "hard-light"u8,
        CompositeMode.SoftLight => "soft-light"u8,
        CompositeMode.Difference => "difference"u8,
        CompositeMode.Exclusion => "exclusion"u8,
        CompositeMode.Multiply => "multiply"u8,
        CompositeMode.HslHue => "hue"u8,
        CompositeMode.HslSaturation => "saturation"u8,
        CompositeMode.HslColor => "color"u8,
        CompositeMode.HslLuminosity => "luminosity"u8,
        _ => default,
    };

    private struct SvgRgba(float r, float g, float b, float a)
    {
        public float R = r, G = g, B = b, A = a;
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    private static SvgRgba RgbaFromColor(Color c) => new(c.Red / 255f, c.Green / 255f, c.Blue / 255f, c.Alpha / 255f);

    private static Color ColorFromRgba(in SvgRgba c)
    {
        uint r = (uint)HbFloat.RoundF(Clamp01(c.R) * 255f);
        uint g = (uint)HbFloat.RoundF(Clamp01(c.G) * 255f);
        uint b = (uint)HbFloat.RoundF(Clamp01(c.B) * 255f);
        uint a = (uint)HbFloat.RoundF(Clamp01(c.A) * 255f);
        return HarfBuzz.Color.FromBgra((byte)b, (byte)g, (byte)r, (byte)a);
    }

    private static SvgRgba LerpRgba(in SvgRgba c0, in SvgRgba c1, float t) =>
        new(Lerp(c0.R, c1.R, t), Lerp(c0.G, c1.G, t), Lerp(c0.B, c1.B, t), Lerp(c0.A, c1.A, t));

    private static void SvgAddSweepPatch(VectorBuffer body, uint precision, float cx, float cy, float radius,
        float a0, in SvgRgba c0In, float a1, in SvgRgba c1In)
    {
        const float MaxAngle = HbFloat.Pi / 16f;
        const float MinAngle = HbFloat.Pi / 360f;
        const float ColorStep = 4f / 255f;
        float span = MathF.Abs(a1 - a0);
        if (!(span > 0f && span < 7f))
        {
            return;
        }
        float dc = HbFloat.Max(HbFloat.Max(MathF.Abs(c1In.R - c0In.R), MathF.Abs(c1In.G - c0In.G)),
                               HbFloat.Max(MathF.Abs(c1In.B - c0In.B), MathF.Abs(c1In.A - c0In.A)));
        int numSplits = Math.Max((int)MathF.Ceiling(span / MaxAngle), Math.Min((int)MathF.Ceiling(dc / ColorStep), (int)(span / MinAngle)));
        radius /= MathF.Cos(MaxAngle / 2f);
        body.Append("<g shape-rendering=\"crispEdges\">\n"u8);
        bool opaque = c0In.A >= 1f && c1In.A >= 1f;
        float sp0x = cx + (radius * MathF.Cos(a0)), sp0y = cy + (radius * MathF.Sin(a0));
        SvgRgba color0 = c0In;
        for (int a = 0; a < numSplits; a++)
        {
            float k = (a + 1f) / numSplits;
            float angle1 = Lerp(a0, a1, k);
            SvgRgba color1 = LerpRgba(c0In, c1In, k);
            float sp1x = cx + (radius * MathF.Cos(angle1)), sp1y = cy + (radius * MathF.Sin(angle1));
            Color mid = ColorFromRgba(LerpRgba(color0, color1, 0.5f));
            body.Append("<path d=\"M"u8);
            body.AppendNum(cx, precision);
            body.AppendC(',');
            body.AppendNum(cy, precision);
            body.Append("L"u8);
            body.AppendNum(sp0x, precision);
            body.AppendC(',');
            body.AppendNum(sp0y, precision);
            body.Append("L"u8);
            body.AppendNum(sp1x, precision);
            body.AppendC(',');
            body.AppendNum(sp1y, precision);
            if (opaque && a + 1 < numSplits)
            {
                float angle2 = Lerp(a0, a1, (a + 2f) / numSplits);
                body.Append("L"u8);
                body.AppendNum(cx + (radius * MathF.Cos(angle2)), precision);
                body.AppendC(',');
                body.AppendNum(cy + (radius * MathF.Sin(angle2)), precision);
            }
            body.Append("Z\" fill=\""u8);
            body.AppendSvgColor(mid, true);
            body.Append("\"/>\n"u8);
            sp0x = sp1x;
            sp0y = sp1y;
            color0 = color1;
        }
        body.Append("</g>\n"u8);
    }

    private struct SvgSweepSink(VectorBuffer body, uint precision, float cx, float cy, float radius) : PaintHelpers.ISweepTileSink
    {
        public readonly void Patch(float a0, Color c0, float a1, Color c1)
        {
            if (body.InError)
            {
                return;
            }
            SvgAddSweepPatch(body, precision, cx, cy, radius, a0, RgbaFromColor(c0), a1, RgbaFromColor(c1));
        }
    }

    private void SvgPushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (_transformGroupOverflowDepth != 0)
        {
            _transformGroupOverflowDepth++;
            return;
        }
        if (_transformGroupDepth >= 64)
        {
            _transformGroupOverflowDepth = 1;
            return;
        }
        bool opened = !(MathF.Abs(xx - 1f) < 1e-6f && MathF.Abs(yx) < 1e-6f && MathF.Abs(xy) < 1e-6f &&
                        MathF.Abs(yy - 1f) < 1e-6f && MathF.Abs(Sx(dx)) < 1e-6f && MathF.Abs(Sy(dy)) < 1e-6f);
        _transformGroupOpenMask = (_transformGroupOpenMask << 1) | (opened ? 1ul : 0ul);
        _transformGroupDepth++;
        if (!opened)
        {
            return;
        }
        VectorBuffer body = CurrentBody;
        uint start = (uint)body.Length;
        uint sprec = _defs.ScalePrecision;
        body.Append("<g transform=\"matrix("u8);
        body.AppendNum(xx, sprec);
        body.AppendC(',');
        body.AppendNum(yx, sprec);
        body.AppendC(',');
        body.AppendNum(xy, sprec);
        body.AppendC(',');
        body.AppendNum(yy, sprec);
        body.AppendC(',');
        body.AppendNum(Sx(dx));
        body.AppendC(',');
        body.AppendNum(Sy(dy));
        body.Append(")\">\n"u8);
        TransformOpened(start, new PaintTransform(xx, yx, xy, yy, Sx(dx), Sy(dy)));
    }

    private void SvgPopTransform()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (_transformGroupOverflowDepth != 0)
        {
            _transformGroupOverflowDepth--;
            return;
        }
        if (_transformGroupDepth == 0)
        {
            return;
        }
        _transformGroupDepth--;
        bool opened = (_transformGroupOpenMask & 1ul) != 0;
        _transformGroupOpenMask >>= 1;
        if (opened && ScopeClosed())
        {
            CurrentBody.Append("</g>\n"u8);
        }
    }

    private void SvgFillGlyph(uint glyph, Font font, Color color)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        HbExtents extents = DrawGlyphPath(font, glyph);
        VectorBuffer body = CurrentBody;
        body.Append("<path d=\""u8);
        body.Append(_path);
        body.Append("\" fill=\""u8);
        body.AppendSvgColor(color, true);
        body.Append("\"/>\n"u8);
        Painted(extents);
    }

    private void SvgPushClipGlyph(uint glyph, Font font)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        HbExtents extents = DrawGlyphPath(font, glyph);
        uint defId = _pathDefCount++;
        _defs.Append("<path id=\""u8);
        _defs.Append(_idPrefix);
        _defs.AppendC('p');
        _defs.AppendUnsigned(defId);
        _defs.Append("\" d=\""u8);
        _defs.Append(_path);
        _defs.Append("\"/>\n"u8);
        _defs.Append("<clipPath id=\""u8);
        _defs.Append(_idPrefix);
        _defs.Append("clip-p"u8);
        _defs.AppendUnsigned(defId);
        _defs.Append("\"><use href=\"#"u8);
        _defs.Append(_idPrefix);
        _defs.AppendC('p');
        _defs.AppendUnsigned(defId);
        _defs.Append("\"/></clipPath>\n"u8);
        uint start = (uint)CurrentBody.Length;
        CurrentBody.Append("<g clip-path=\"url(#"u8);
        CurrentBody.Append(_idPrefix);
        CurrentBody.Append("clip-p"u8);
        CurrentBody.AppendUnsigned(defId);
        CurrentBody.Append(")\">\n"u8);
        ClipOpened(start, extents);
    }

    private void SvgPushClipRectangle(float xmin, float ymin, float xmax, float ymax)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        float x = Sx(xmin), y = Sy(ymin);
        float width = Sx(xmax - xmin), height = Sy(ymax - ymin);
        if (width < 0f)
        {
            x += width;
            width = -width;
        }
        if (height < 0f)
        {
            y += height;
            height = -height;
        }
        uint clipId = _clipRectCounter++;
        _defs.Append("<clipPath id=\""u8);
        _defs.Append(_idPrefix);
        _defs.AppendC('c');
        _defs.AppendUnsigned(clipId);
        _defs.Append("\"><rect x=\""u8);
        _defs.AppendNum(x);
        _defs.Append("\" y=\""u8);
        _defs.AppendNum(y);
        _defs.Append("\" width=\""u8);
        _defs.AppendNum(width);
        _defs.Append("\" height=\""u8);
        _defs.AppendNum(height);
        _defs.Append("\"/></clipPath>\n"u8);
        uint start = (uint)CurrentBody.Length;
        CurrentBody.Append("<g clip-path=\"url(#"u8);
        CurrentBody.Append(_idPrefix);
        CurrentBody.AppendC('c');
        CurrentBody.AppendUnsigned(clipId);
        CurrentBody.Append(")\">\n"u8);
        ClipOpened(start, new HbExtents(HbFloat.Min(Sx(xmin), Sx(xmax)), HbFloat.Min(Sy(ymin), Sy(ymax)),
            HbFloat.Max(Sx(xmin), Sx(xmax)), HbFloat.Max(Sy(ymin), Sy(ymax))));
    }

    private IGlyphOutlineSink? SvgPushClipPathStart()
    {
        if (!EnsureInitialized())
        {
            return null;
        }
        _path.Clear();
        _clipPathSink.Set(VectorFormat.Svg, _path, Precision, _xScaleFactor, _yScaleFactor, this, trackExtents: true);
        _clipPathSinkHasExtents = true;
        return _clipPathSink;
    }

    private void SvgPushClipPathEnd()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        uint clipId = _clipPathCounter++;
        _defs.Append("<clipPath id=\""u8);
        _defs.Append(_idPrefix);
        _defs.Append("cp"u8);
        _defs.AppendUnsigned(clipId);
        _defs.Append("\"><path d=\""u8);
        _defs.Append(_path);
        _defs.Append("\"/></clipPath>\n"u8);
        uint start = (uint)CurrentBody.Length;
        CurrentBody.Append("<g clip-path=\"url(#"u8);
        CurrentBody.Append(_idPrefix);
        CurrentBody.Append("cp"u8);
        CurrentBody.AppendUnsigned(clipId);
        CurrentBody.Append(")\">\n"u8);
        if (_clipPathSinkHasExtents)
        {
            _clipPathSinkHasExtents = false;
            ClipOpened(start, _clipPathSink.Extents);
        }
        else
        {
            ScopeOpened(start);
        }
    }

    private void SvgColor(Color color)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        VectorBuffer body = CurrentBody;
        body.Append("<rect x=\"-32767\" y=\"-32767\" width=\"65534\" height=\"65534\" fill=\""u8);
        body.AppendSvgColor(color, true);
        body.Append("\"/>\n"u8);
        Painted();
    }

    private bool SvgImage(ReadOnlySpan<byte> data, uint width, uint height, Tag format, GlyphExtents? extents)
    {
        if (!EnsureInitialized())
        {
            return false;
        }
        VectorBuffer body = CurrentBody;
        if (format != PaintImageFormat.Png)
        {
            return false;
        }
        if (extents is not { } ext || width == 0 || height == 0)
        {
            return false;
        }
        if (data.IsEmpty)
        {
            return false;
        }
        body.Append("<g transform=\"translate("u8);
        body.AppendNum(Sx(ext.XBearing));
        body.AppendC(',');
        body.AppendNum(Sy(ext.YBearing));
        body.Append(") scale("u8);
        body.AppendNum(Sx(ext.Width) / width);
        body.AppendC(',');
        body.AppendNum(Sy(ext.Height) / height);
        body.Append(")\">\n"u8);
        body.Append("<image href=\"data:image/png;base64,"u8);
        body.AppendBase64(data);
        body.Append("\" width=\""u8);
        body.AppendNum(width);
        body.Append("\" height=\""u8);
        body.AppendNum(height);
        body.Append("\"/>\n</g>\n"u8);
        HbExtents e = VectorGeometry.FromGlyphExtents(ext);
        Painted(new HbExtents(HbFloat.Min(Sx(e.XMin), Sx(e.XMax)), HbFloat.Min(Sy(e.YMin), Sy(e.YMax)),
            HbFloat.Max(Sx(e.XMin), Sx(e.XMax)), HbFloat.Max(Sy(e.YMin), Sy(e.YMax))));
        return true;
    }

    private void SvgAppendGradientRect(uint gradId)
    {
        CurrentBody.Append("<rect x=\"-32767\" y=\"-32767\" width=\"65534\" height=\"65534\" fill=\"url(#"u8);
        CurrentBody.Append(_idPrefix);
        CurrentBody.Append("gr"u8);
        CurrentBody.AppendUnsigned(gradId);
        CurrentBody.Append(")\"/>\n"u8);
        Painted();
    }

    private void SvgLinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (!FetchColorStops(colorLine) || !PaintHelpers.GiveLength(_colorStopsScratch, colorLine.Extend))
        {
            return;
        }
        PaintHelpers.NormalizeColorLine(_colorStopsScratch.Span, out float mn, out float mx);
        PremultiplyColorStops();
        uint gradId = _gradientCounter++;
        uint precision = SvgGradientPrecision(_defs, colorLine.Extend);
        PaintHelpers.ReduceLinearAnchors(x0, y0, x1, y1, x2, y2, out float lx0, out float ly0, out float lx1, out float ly1);
        float gx0 = lx0 + (mn * (lx1 - lx0));
        float gy0 = ly0 + (mn * (ly1 - ly0));
        float gx1 = lx0 + (mx * (lx1 - lx0));
        float gy1 = ly0 + (mx * (ly1 - ly0));
        if (gx0 == gx1 && gy0 == gy1)
        {
            return;
        }
        _defs.Append("<linearGradient id=\""u8);
        _defs.Append(_idPrefix);
        _defs.Append("gr"u8);
        _defs.AppendUnsigned(gradId);
        _defs.Append("\" gradientUnits=\"userSpaceOnUse\" x1=\""u8);
        _defs.AppendNum(Sx(gx0), precision);
        _defs.Append("\" y1=\""u8);
        _defs.AppendNum(Sy(gy0), precision);
        _defs.Append("\" x2=\""u8);
        _defs.AppendNum(Sx(gx1), precision);
        _defs.Append("\" y2=\""u8);
        _defs.AppendNum(Sy(gy1), precision);
        _defs.Append("\" spreadMethod=\""u8);
        _defs.Append(SvgExtendModeStr(colorLine.Extend));
        _defs.Append("\">\n"u8);
        SvgEmitColorStops(_defs, _colorStopsScratch.Span);
        _defs.Append("</linearGradient>\n"u8);
        SvgAppendGradientRect(gradId);
    }

    private void SvgRadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        if (!EnsureInitialized())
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
        if (!PaintHelpers.RadialGradientCircles(_colorStopsScratch, colorLine.Extend, ref gx0, ref gy0, ref gr0, ref gx1, ref gy1, ref gr1))
        {
            return;
        }
        uint gradId = _gradientCounter++;
        uint precision = SvgGradientPrecision(_defs, colorLine.Extend);
        _defs.Append("<radialGradient id=\""u8);
        _defs.Append(_idPrefix);
        _defs.Append("gr"u8);
        _defs.AppendUnsigned(gradId);
        _defs.Append("\" gradientUnits=\"userSpaceOnUse\" cx=\""u8);
        _defs.AppendNum(Sx(gx1), precision);
        _defs.Append("\" cy=\""u8);
        _defs.AppendNum(Sy(gy1), precision);
        _defs.Append("\" r=\""u8);
        _defs.AppendNum(Sx(gr1), precision);
        _defs.Append("\" fx=\""u8);
        _defs.AppendNum(Sx(gx0), precision);
        _defs.Append("\" fy=\""u8);
        _defs.AppendNum(Sy(gy0), precision);
        if (gr0 > 0)
        {
            _defs.Append("\" fr=\""u8);
            _defs.AppendNum(Sx(gr0), precision);
        }
        _defs.Append("\" spreadMethod=\""u8);
        _defs.Append(SvgExtendModeStr(colorLine.Extend));
        _defs.Append("\">\n"u8);
        SvgEmitColorStops(_defs, _colorStopsScratch.Span);
        _defs.Append("</radialGradient>\n"u8);
        SvgAppendGradientRect(gradId);
    }

    private void SvgSweepGradient(ColorLine colorLine, float cx, float cy, float startAngle, float endAngle)
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (!FetchColorStops(colorLine))
        {
            return;
        }
        PaintHelpers.NormalizeColorLine(_colorStopsScratch.Span, out float mn, out float mx);
        PremultiplySweepColorStops(colorLine.Extend, (mx - mn) * (endAngle - startAngle));
        float ga0 = startAngle + (mn * (endAngle - startAngle));
        float ga1 = startAngle + (mx * (endAngle - startAngle));
        float scx = Sx(cx), scy = Sy(cy);
        float radius = SweepRadius(scx, scy, 32767f);
        if (radius <= 0f)
        {
            return;
        }
        var sink = new SvgSweepSink(CurrentBody, Precision, scx, scy, radius);
        PaintHelpers.SweepGradientTiles(_colorStopsScratch.Span, colorLine.Extend, ga0, ga1, ref sink);
        Painted();
    }

    private void SvgAppendId(VectorBuffer buf, char kind, uint id)
    {
        buf.Append(_idPrefix);
        buf.AppendC(kind);
        buf.AppendUnsigned(id);
    }

    private static void SvgAppendGroup(VectorBuffer buf, VectorPaintGroup group)
    {
        if (group.Blended)
        {
            buf.Append("<g style=\"isolation:isolate\">\n"u8);
        }
        buf.Append(group);
        if (group.Blended)
        {
            buf.Append("</g>\n"u8);
        }
    }

    private uint SvgDefineGroup(VectorPaintGroup group)
    {
        uint id = _groupDefCount++;
        _defs.Append("<g id=\""u8);
        SvgAppendId(_defs, 'g', id);
        _defs.Append(group.Blended ? "\" style=\"isolation:isolate\">\n"u8 : "\">\n"u8);
        _defs.Append(group);
        _defs.Append("</g>\n"u8);
        return id;
    }

    private void SvgAppendGroupOrUse(VectorBuffer buf, VectorPaintGroup? group, uint groupId)
    {
        if (group is not null)
        {
            buf.Append(group);
            return;
        }
        buf.Append("<use href=\"#"u8);
        SvgAppendId(buf, 'g', groupId);
        buf.Append("\"/>\n"u8);
    }

    private void SvgAppendMaskRect(VectorBuffer buf, in VectorBounds bounds)
    {
        HbExtents box = HbExtents.Void;
        if (BoxAround(bounds, GroupCtm, ref box))
        {
            buf.Append("<rect x=\""u8);
            buf.AppendNum(box.XMin);
            buf.Append("\" y=\""u8);
            buf.AppendNum(box.YMin);
            buf.Append("\" width=\""u8);
            buf.AppendNum(box.XMax - box.XMin);
            buf.Append("\" height=\""u8);
            buf.AppendNum(box.YMax - box.YMin);
            buf.AppendC('"');
            return;
        }
        buf.Append("<rect x=\"-32767\" y=\"-32767\" width=\"65534\" height=\"65534\""u8);
    }

    private uint SvgDefineMask(VectorPaintGroup? group, uint groupId, bool inverse, in VectorBounds bounds)
    {
        uint alphaId = _maskCounter++;
        _defs.Append("<mask id=\""u8);
        SvgAppendId(_defs, 'm', alphaId);
        _defs.Append("\" mask-type=\"alpha\">\n"u8);
        SvgAppendGroupOrUse(_defs, group, groupId);
        _defs.Append("</mask>\n"u8);
        uint id = _maskCounter++;
        _defs.Append("<mask id=\""u8);
        SvgAppendId(_defs, 'm', id);
        _defs.Append("\">\n"u8);
        if (inverse)
        {
            SvgAppendMaskRect(_defs, bounds);
            _defs.Append(" fill=\"#FFF\"/>\n"u8);
        }
        SvgAppendMaskRect(_defs, bounds);
        if (!inverse)
        {
            _defs.Append(" fill=\"#FFF\""u8);
        }
        _defs.Append(" mask=\"url(#"u8);
        SvgAppendId(_defs, 'm', alphaId);
        _defs.Append(")\"/>\n</mask>\n"u8);
        return id;
    }

    private void SvgPaintMasked(uint maskId, VectorPaintGroup? group, uint groupId, bool plus = false)
    {
        VectorBuffer body = CurrentBody;
        body.Append("<g mask=\"url(#"u8);
        SvgAppendId(body, 'm', maskId);
        if (plus)
        {
            body.Append(")\" style=\"mix-blend-mode:"u8);
            body.Append(SvgBlendPlus);
            body.Append("\">\n"u8);
        }
        else
        {
            body.Append(")\">\n"u8);
        }
        SvgAppendGroupOrUse(body, group, groupId);
        body.Append("</g>\n"u8);
    }

    private void SvgCloseScopes(ref VectorPaintGroup src, VectorBuffer opening)
    {
        uint count = CloseScopes("</g>\n"u8, opening);
        if (count == 0)
        {
            return;
        }
        var under = new VectorPaintGroup
        {
            Base = src.Base,
            Referred = src.Referred,
            Blended = src.Blended,
            Bounds = src.Bounds,
        };
        under.Append(opening);
        under.Append(src);
        for (uint i = 0; i < count; i++)
        {
            under.Append("</g>\n"u8);
        }
        // src = std::move (under): the derived members are assigned, the storage swapped.
        src.Precision = under.Precision;
        src.Overflowed = under.Overflowed;
        src.Base = under.Base;
        src.ScopeBase = under.ScopeBase;
        src.Referred = under.Referred;
        src.Blended = under.Blended;
        src.Bounds = under.Bounds;
        src.SwapStorage(under);
    }

    private void SvgComposite(VectorPaintGroup src, CompositeMode mode)
    {
        VectorPaintGroup dst = CurrentGroup;
        var opening = new VectorBuffer();
        SvgCloseScopes(ref src, opening);
        if (dst.InError)
        {
            return;
        }
        VectorPaintGroup backdrop = dst.MoveOut();
        dst.Referred = 0;
        dst.Blended = false;
        switch (mode)
        {
            case CompositeMode.Src:
                SvgAppendGroup(dst, src);
                dst.Referred = src.Referred;
                break;
            case CompositeMode.DestOver:
                SvgAppendGroup(dst, src);
                SvgAppendGroup(dst, backdrop);
                dst.Referred = src.Referred + backdrop.Referred;
                break;
            case CompositeMode.SrcIn:
            case CompositeMode.SrcOut:
            {
                uint mask = SvgDefineMask(backdrop, 0, mode == CompositeMode.SrcOut, src.Bounds);
                SvgPaintMasked(mask, src, 0);
                dst.Referred = src.Referred + backdrop.Work;
                break;
            }
            case CompositeMode.DestIn:
            case CompositeMode.DestOut:
            {
                uint mask = SvgDefineMask(src, 0, mode == CompositeMode.DestOut, backdrop.Bounds);
                SvgPaintMasked(mask, backdrop, 0);
                dst.Referred = backdrop.Referred + src.Work;
                break;
            }
            case CompositeMode.SrcAtop:
            case CompositeMode.DestAtop:
            case CompositeMode.Xor:
            {
                uint lower = SvgDefineGroup(backdrop);
                uint upper = SvgDefineGroup(src);
                VectorBounds lowerBounds = backdrop.Bounds, upperBounds = src.Bounds;
                if (mode == CompositeMode.DestAtop)
                {
                    (lower, upper) = (upper, lower);
                    (lowerBounds, upperBounds) = (upperBounds, lowerBounds);
                }
                uint lowerMask = SvgDefineMask(null, upper, true, lowerBounds);
                uint upperMask = SvgDefineMask(null, lower, mode == CompositeMode.Xor, upperBounds);
                SvgPaintMasked(lowerMask, null, lower);
                SvgPaintMasked(upperMask, null, upper, true);
                dst.Referred = 2 * (src.Work + backdrop.Work);
                dst.Blended = true;
                break;
            }
            default:
                break;
        }
        dst.Bounds = backdrop.Bounds;
        dst.Bounds.Union(src.Bounds);
        ReopenScopes(opening);
        if (src.InError || backdrop.InError || _defs.InError)
        {
            dst.Overflowed = true;
        }
    }

    private void SvgPopGroup(CompositeMode mode)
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
            CurrentBody.Append("</g>\n"u8);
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
        ReadOnlySpan<byte> blend = SvgCompositeModeStr(mode);
        if (blend.IsEmpty)
        {
            SvgComposite(group, mode);
            return;
        }
        bool blending = mode != CompositeMode.SrcOver;
        var opening = new VectorBuffer();
        if (blending)
        {
            SvgCloseScopes(ref group, opening);
        }
        body.Append("<g style=\"mix-blend-mode:"u8);
        body.Append(blend);
        if (group.Blended && !blending)
        {
            body.Append(";isolation:isolate"u8);
        }
        body.Append("\">\n"u8);
        body.Append(group);
        body.Append("</g>\n"u8);
        body.Referred += group.Referred;
        body.Bounds.Union(group.Bounds);
        if (blending)
        {
            body.Blended = true;
            ReopenScopes(opening);
            if (group.InError)
            {
                body.Overflowed = true;
            }
        }
    }

    private byte[]? RenderSvg()
    {
        if (!_hasExtents)
        {
            return null;
        }
        if (!EnsureInitialized())
        {
            return null;
        }
        VectorPaintGroup root = _groupStack[0];
        var output = new VectorBuffer(_defs.Length + root.Length + 320);
        float vbX = _extents.X;
        float vbY = -(_extents.Y + _extents.Height);
        float vbW = _extents.Width;
        float vbH = _extents.Height;
        output.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\""u8);
        output.AppendNum(vbX);
        output.AppendC(' ');
        output.AppendNum(vbY);
        output.AppendC(' ');
        output.AppendNum(vbW);
        output.AppendC(' ');
        output.AppendNum(vbH);
        output.Append("\" width=\""u8);
        output.AppendNum(vbW);
        output.Append("\" height=\""u8);
        output.AppendNum(vbH);
        output.Append("\">\n"u8);
        if (_defs.Length != 0)
        {
            output.Append("<defs>\n"u8);
            output.Append(_defs);
            output.Append("</defs>\n"u8);
        }
        VectorDraw.AppendSvgBackground(output, _background, vbX, vbY, vbW, vbH);
        output.Append(root.Blended
            ? "<g transform=\"scale(1,-1)\" style=\"isolation:isolate\">\n"u8
            : "<g transform=\"scale(1,-1)\">\n"u8);
        output.Append(root);
        output.Append("</g>\n"u8);
        output.Append("</svg>\n"u8);
        return output.InError ? null : output.ToArray();
    }
}
