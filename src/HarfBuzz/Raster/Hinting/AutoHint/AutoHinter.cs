// Port of skrifa 0.40 outline/autohint/instance.rs (Instance::new / Instance::draw), hint/mod.rs
// (hint_outline) and the lazy style metrics set of metrics/mod.rs (UnscaledStyleMetricsSet::Lazy).
using HarfBuzz.Raster.Hinting.TrueType;
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>
/// The automatic hinter's per-font state: glyph styles and the unscaled metrics of each style, computed on
/// first use and shared by every size (skrifa recomputes them per hinting instance; the results are the same).
/// Thread-safe.
/// </summary>
internal sealed class AutoHintFace
{
    private readonly AhFont _font;
    private readonly Lazy<GlyphStyleMap> _styles;
    private UnscaledStyleMetrics?[]? _metrics;
    private readonly bool _isFixedWidth;
    private readonly bool _isItalic;

    public AutoHintFace(FontFace face, TtOutlines outlines, short[] coords, AutohintShaping shaping = AutohintShaping.Nominal)
    {
        var tables = new SfntTables(face);
        var maxp = tables.Get("maxp").Span;
        // CmapIterLimits::default_for_font: maxp's glyph count, or u16::MAX without maxp.
        int limit = maxp.Length >= 6 ? U16(maxp, 4) : ushort.MaxValue;
        var charmap = new AhCharmap(tables.Get("cmap"), limit);
        // skrifa's Shaper::new: the GSUB is read only in best-effort mode.
        AhShaper? shaper = shaping == AutohintShaping.BestEffort ? new AhShaper(tables.Get("GSUB").Span, charmap) : null;
        _font = new AhFont(outlines, charmap, coords, shaper);
        _styles = new Lazy<GlyphStyleMap>(() => new GlyphStyleMap(outlines.GlyphCount, _font.Charmap, shaper), LazyThreadSafetyMode.ExecutionAndPublication);
        var post = tables.Get("post").Span;
        _isFixedWidth = post.Length >= 16 && U32(post, 12) != 0;
        _isItalic = ReadIsItalic(tables);
    }

    /// <summary>skrifa's <c>Attributes::new(font).style != Style::Normal</c>.</summary>
    private static bool ReadIsItalic(SfntTables tables)
    {
        var os2 = tables.Get("OS/2").Span;
        // read-fonts parses OS/2 version 0 (78 bytes) at least.
        if (os2.Length >= 78)
        {
            int fsSelection = U16(os2, 62);
            // ITALIC or OBLIQUE.
            return (fsSelection & 0x0001) != 0 || (fsSelection & 0x0200) != 0;
        }
        var head = tables.Get("head").Span;
        return head.Length >= 54 && (U16(head, 44) & 0x0002) != 0;
    }

    public AhFont Font => _font;

    public GlyphStyleMap Styles => _styles.Value;

    /// <summary><c>UnscaledStyleMetricsSet::get</c> (lazy).</summary>
    public UnscaledStyleMetrics? GetMetrics(GlyphStyle style, AhScratch scratch)
    {
        var styles = Styles;
        int index = styles.MetricsIndex(style);
        if (index < 0)
        {
            return null;
        }
        var all = Volatile.Read(ref _metrics);
        if (all is null)
        {
            Interlocked.CompareExchange(ref _metrics, new UnscaledStyleMetrics?[styles.MetricsCount], null);
            all = _metrics!;
        }
        if ((uint)index >= (uint)all.Length)
        {
            return null;
        }
        var metrics = Volatile.Read(ref all[index]);
        if (metrics is not null)
        {
            return metrics;
        }
        if (style.StyleClass is not { } styleClass)
        {
            return null;
        }
        metrics = AhStyleMetrics.ComputeUnscaled(_font, styleClass, scratch);
        return Interlocked.CompareExchange(ref all[index], metrics, null) ?? metrics;
    }

    public bool IsFixedWidth => _isFixedWidth;

    public bool IsItalic => _isItalic;
}

/// <summary>Draws glyphs with skrifa's automatic hinter (<c>Engine::Auto</c>). Owns scratch buffers; not thread-safe.</summary>
internal sealed class AutoHinter
{
    private readonly AhScratch _scratch = new();
    private readonly AhOutline _outline = new();
    private readonly AhAxis _axis = new();
    private readonly ScaledStyleMetrics _scaled = new();
    private TtPoint[] _pathPoints = new TtPoint[96];
    private byte[] _pathFlags = new byte[96];

    /// <summary>Horizontal edge positions used to adjust the advance (skrifa's <c>EdgeMetrics</c>).</summary>
    private struct EdgeMetrics
    {
        public int LeftOpos, LeftPos, RightOpos, RightPos;
    }

    /// <summary>
    /// <c>Instance::draw</c>: hints <paramref name="glyph"/> at <paramref name="ppem"/> (null: unscaled) for
    /// <paramref name="target"/> into <paramref name="output"/>. Returns false when the glyph cannot be drawn.
    /// </summary>
    public bool Draw(AutoHintFace face, int glyph, float? ppem, HintingTarget target, HintedOutline output)
    {
        output.Clear();
        var font = face.Font;
        // swash: OutlineGlyphCollection::get.
        if (!font.HasGlyph((uint)glyph))
        {
            return false;
        }
        if (!face.Styles.TryGetStyle(glyph, out GlyphStyle style))
        {
            return false;
        }
        if (face.GetMetrics(style, _scratch) is not { } metrics)
        {
            return false;
        }
        int unitsPerEm = font.Outlines.UnitsPerEm;
        var scale = AhScale.Create(ppem ?? unitsPerEm, unitsPerEm, face.IsItalic, target, metrics.StyleClass.Script.Group);
        var outline = _outline;
        if (!outline.Fill(_scratch.Loader, font.Outlines, font.Coords, glyph))
        {
            return false;
        }
        int xScale = HintOutline(outline, metrics, scale, style, out bool hasEdgeMetrics, out EdgeMetrics edgeMetrics);
        int hAdvance = outline.Advance;
        int pp1x = 0;
        int pp2x = HintMath.Mul(hAdvance, xScale);
        bool isLight = target.IsLight || target.HasPreserveLinearMetrics;
        // FreeType afloader.c: adjust the side bearings unless in light mode.
        if (!isLight && (scale.Flags & AhScale.NoAdvance) == 0 && hasEdgeMetrics)
        {
            int oldRsb = pp2x - edgeMetrics.RightOpos;
            int oldLsb = edgeMetrics.LeftOpos;
            int newLsb = edgeMetrics.LeftPos;
            int pp1xUh = newLsb - oldLsb;
            int pp2xUh = edgeMetrics.RightPos + oldRsb;
            if (oldLsb < 24)
            {
                pp1xUh -= 8;
            }
            if (oldRsb < 24)
            {
                pp2xUh += 8;
            }
            pp1x = AhMath.PixRound(pp1xUh);
            pp2x = AhMath.PixRound(pp2xUh);
            if (pp1x >= newLsb && oldLsb > 0)
            {
                pp1x -= 64;
            }
            if (pp2x <= edgeMetrics.RightPos && oldRsb > 0)
            {
                pp2x += 64;
            }
        }
        else
        {
            pp1x = AhMath.PixRound(pp1x);
            pp2x = AhMath.PixRound(pp2x);
        }
        if (pp1x != 0)
        {
            foreach (ref AhPoint p in outline.PointSpan)
            {
                p.X -= pp1x;
            }
        }
        outline.ToPath(output, ref _pathPoints, ref _pathFlags);
        // FreeType afloader.c: glyphs without an advance keep none; fixed-width fonts, and digits that all have the
        // same width, keep the scaled advance (except in light mode).
        bool keepsAdvance = !target.IsLight && (face.IsFixedWidth || (style.IsDigit && metrics.DigitsHaveSameWidth));
        output.Advance = hAdvance == 0 ? 0 : AhMath.PixRound(keepsAdvance ? HintMath.Mul(hAdvance, xScale) : pp2x - pp1x);
        return true;
    }

    /// <summary>The complete hinting process (skrifa's <c>hint_outline</c>); returns the adjusted x scale.</summary>
    private int HintOutline(AhOutline outline, UnscaledStyleMetrics metrics, AhScale initialScale, GlyphStyle glyphStyle, out bool hasEdgeMetrics, out EdgeMetrics edgeMetrics)
    {
        var scaled = _scaled;
        AhStyleMetrics.Scale(metrics, initialScale, scaled);
        AhScale scale = scaled.Scale;
        var axis = _axis;
        bool hintTopToBottom = metrics.StyleClass.Script.HintTopToBottom;
        outline.Scale(scale);
        int xScale = scale.XScale;
        hasEdgeMetrics = false;
        edgeMetrics = default;
        ScriptGroup group = metrics.StyleClass.Script.Group;
        // The default script group is not hinted without alignment zones (FreeType's dummy hinter).
        if (group == ScriptGroup.Default && scaled.Axes[AhAxis.Vertical].BlueCount == 0)
        {
            return xScale;
        }
        for (int dim = 0; dim < 2; dim++)
        {
            if ((dim == AhAxis.Horizontal && (scale.Flags & AhScale.NoHorizontal) != 0)
                || (dim == AhAxis.Vertical && (scale.Flags & AhScale.NoVertical) != 0))
            {
                continue;
            }
            axis.Reset(dim, outline.Orientation);
            AhSegments.ComputeSegments(outline, axis, group);
            AhSegments.LinkSegments(outline, axis, scaled.Axes[dim].Scale, group, metrics.Axes[dim].MaxWidth);
            AhEdges.ComputeEdges(axis, scaled.Axes[dim], hintTopToBottom, scale.YScale, group);
            if (dim == AhAxis.Vertical)
            {
                if (group != ScriptGroup.Default || !glyphStyle.IsNonBase)
                {
                    var scaledAxis = scaled.Axes[dim];
                    AhEdges.ComputeBlueEdges(axis, scale, metrics.Axes[dim].BlueSpan, scaledAxis.Blues.AsSpan(0, scaledAxis.BlueCount), group);
                }
            }
            else
            {
                xScale = scaled.Axes[0].Scale;
            }
            AhHintEdges.HintEdges(axis, scaled.Axes[dim], group, scale, hintTopToBottom);
            AhHintOutline.AlignEdgePoints(outline, axis, group, scale);
            AhHintOutline.AlignStrongPoints(outline, axis);
            AhHintOutline.AlignWeakPoints(outline, dim);
            if (dim == 0 && axis.EdgeCount > 1)
            {
                AhEdge left = axis.Edges[0];
                AhEdge right = axis.Edges[axis.EdgeCount - 1];
                hasEdgeMetrics = true;
                edgeMetrics = new EdgeMetrics { LeftPos = left.Pos, LeftOpos = left.Opos, RightPos = right.Pos, RightOpos = right.Opos };
            }
        }
        return xScale;
    }
}
