namespace HarfBuzz.NativeTests;

/// <summary>The managed port opened over the same bytes as a <see cref="NativeFont"/>.</summary>
public sealed class ManagedFont
{
    /// <summary>Buffer flags both engines shape with, so every glyph flag is produced and compared.</summary>
    public const BufferFlags ShapeFlags = BufferFlags.ProduceUnsafeToConcat;

    private readonly Buffer _buffer = new();
    private readonly FontFace? _outlines;

    public ManagedFont(byte[] data, int index)
    {
        Face = new Face(data, index);
        Font = new Font(Face);
        FontFace.TryLoad(data, index, out _outlines);
    }

    public Face Face { get; }

    public Font Font { get; }

    public ShapedGlyph[] Shape(ShapeRequest request)
    {
        Buffer b = _buffer;
        b.ClearContents();
        b.AddCodepoints(request.Codepoints);
        b.ClusterLevel = request.ClusterLevel;
        b.Flags = ShapeFlags;
        if (request.Direction != Direction.Invalid)
        {
            b.Direction = request.Direction;
        }
        if (request.Language is not null)
        {
            b.Language = Language.FromString(request.Language);
        }
        b.GuessSegmentProperties();
        var features = new Feature[request.Features.Length];
        for (int i = 0; i < features.Length; i++)
        {
            features[i] = Feature.Parse(request.Features[i]);
        }
        Shaper.Shape(Font, b, features);
        ReadOnlySpan<GlyphInfo> info = b.GlyphInfos;
        ReadOnlySpan<GlyphPosition> pos = b.GlyphPositions;
        var result = new ShapedGlyph[info.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new ShapedGlyph(info[i].Codepoint, info[i].Cluster, pos[i].XAdvance, pos[i].YAdvance, pos[i].XOffset, pos[i].YOffset,
                (uint)info[i].Flags);
        }
        return result;
    }

    /// <summary>The glyph outline from <see cref="FontFace"/> (default instance), or null when it cannot be read.</summary>
    public List<PathOp>? Draw(uint glyph)
    {
        if (_outlines is null || glyph > ushort.MaxValue)
        {
            return null;
        }
        var sink = new RecordingSink();
        _outlines.GetGlyphOutline(new GlyphId((ushort)glyph), ref sink);
        return sink.Ops;
    }

    /// <summary>The glyph outline from <see cref="Font.DrawGlyph{TSink}(uint, ref TSink)"/> (with the font's variations).</summary>
    public List<PathOp> DrawWithFont(uint glyph)
    {
        var sink = new RecordingSink();
        Font.DrawGlyph(glyph, ref sink);
        return sink.Ops;
    }

    private struct RecordingSink() : IGlyphOutlineSink
    {
        public readonly List<PathOp> Ops = [];

        public readonly void MoveTo(float x, float y) => Ops.Add(new PathOp('M', x, y));

        public readonly void LineTo(float x, float y) => Ops.Add(new PathOp('L', x, y));

        public readonly void QuadraticTo(float cx, float cy, float x, float y) => Ops.Add(new PathOp('Q', x, y, cx, cy));

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Ops.Add(new PathOp('C', x, y, c1x, c1y, c2x, c2y));

        public readonly void Close() => Ops.Add(new PathOp('Z', 0, 0));
    }
}

/// <summary>Brings both engines' paths to one form: contours as segment lists, no implicit closing line.</summary>
public static class PathNormalizer
{
    public static List<List<PathOp>> Contours(List<PathOp> ops)
    {
        var contours = new List<List<PathOp>>();
        List<PathOp>? current = null;
        PathOp start = default;
        void Finish()
        {
            if (current is null)
            {
                return;
            }
            // HarfBuzz closes with an explicit line to the start point; drop it.
            if (current.Count > 1 && current[^1] is { Kind: 'L' } last && last.X == start.X && last.Y == start.Y)
            {
                current.RemoveAt(current.Count - 1);
            }
            if (current.Count > 1)
            {
                contours.Add(current);
            }
            current = null;
        }
        foreach (PathOp op in ops)
        {
            switch (op.Kind)
            {
                case 'M':
                    Finish();
                    start = op;
                    current = [op];
                    break;
                case 'Z':
                    Finish();
                    break;
                default:
                    current ??= [start];
                    current.Add(op);
                    break;
            }
        }
        Finish();
        return contours;
    }
}
