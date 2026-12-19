// Port of skrifa 0.40 outline/autohint/topo/mod.rs (axis, segment and edge records).
namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>A sequence of points with one dominant direction (FreeType's <c>AF_SegmentRec</c>).</summary>
internal struct AhSegment
{
    public const byte Normal = 0;
    public const byte Round = 1;
    public const byte Serif = 2;
    public const byte Done = 4;
    public const byte Neutral = 8;

    public byte Flags;
    public AhDirection Dir;

    /// <summary>Position of the segment.</summary>
    public short Pos;

    /// <summary>Deviation from the segment position.</summary>
    public short Delta;

    public short MinCoord, MaxCoord;

    /// <summary>Hinted segment height.</summary>
    public short Height;

    /// <summary>Used during stem matching.</summary>
    public int Score, Len;

    /// <summary>Best candidate for a stem link, or -1.</summary>
    public int LinkIx;

    /// <summary>Best candidate for a serif link, or -1.</summary>
    public int SerifIx;

    public ushort FirstIx, LastIx;

    /// <summary>Edge of the segment, or -1.</summary>
    public int EdgeIx;

    /// <summary>Next segment in the edge's segment list, or -1.</summary>
    public int EdgeNextIx;

    public static AhSegment Create(AhDirection dir, int pointIx, int score) => new()
    {
        Dir = dir,
        FirstIx = (ushort)pointIx,
        LastIx = (ushort)pointIx,
        Score = score,
        LinkIx = -1,
        SerifIx = -1,
        EdgeIx = -1,
        EdgeNextIx = -1,
    };
}

/// <summary>A sequence of segments used for grid fitting (FreeType's <c>AF_EdgeRec</c>).</summary>
internal struct AhEdge
{
    public const byte Normal = AhSegment.Normal;
    public const byte Round = AhSegment.Round;
    public const byte Serif = AhSegment.Serif;
    public const byte Done = AhSegment.Done;
    public const byte Neutral = AhSegment.Neutral;

    /// <summary>Original, unscaled position in font units.</summary>
    public short Fpos;

    /// <summary>Original, scaled position.</summary>
    public int Opos;

    /// <summary>Current position.</summary>
    public int Pos;

    public byte Flags;
    public AhDirection Dir;

    /// <summary>Whether <see cref="BlueEdge"/> is set (this is a blue edge).</summary>
    public bool HasBlueEdge;

    public ScaledWidth BlueEdge;

    /// <summary>Linked edge, or -1.</summary>
    public int LinkIx;

    /// <summary>Primary edge for a serif, or -1.</summary>
    public int SerifIx;

    /// <summary>Used to speed up edge interpolation.</summary>
    public int Scale;

    public ushort FirstIx, LastIx;
}

/// <summary>Segments and edges for one dimension of an outline (FreeType's <c>AF_AxisHintsRec</c>). Reused.</summary>
internal sealed class AhAxis
{
    /// <summary>X coordinates: vertical segments and edges.</summary>
    public const int Horizontal = 0;

    /// <summary>Y coordinates: horizontal segments and edges.</summary>
    public const int Vertical = 1;

    public int Dim;
    public AhDirection MajorDir;
    public AhSegment[] Segments = new AhSegment[18];
    public int SegmentCount;
    public AhEdge[] Edges = new AhEdge[12];
    public int EdgeCount;

    public Span<AhSegment> SegmentSpan => Segments.AsSpan(0, SegmentCount);

    public Span<AhEdge> EdgeSpan => Edges.AsSpan(0, EdgeCount);

    public void Reset(int dim, Orientation orientation)
    {
        Dim = dim;
        MajorDir = (dim, orientation) switch
        {
            (Horizontal, Orientation.Clockwise) => AhDirection.Down,
            (Vertical, Orientation.Clockwise) => AhDirection.Right,
            (Horizontal, _) => AhDirection.Up,
            (Vertical, _) => AhDirection.Left,
            _ => AhDirection.None,
        };
        SegmentCount = 0;
        EdgeCount = 0;
    }

    public void PushSegment(in AhSegment segment)
    {
        if (SegmentCount == Segments.Length)
        {
            Array.Resize(ref Segments, Segments.Length * 2);
        }
        Segments[SegmentCount++] = segment;
    }

    /// <summary>Inserts <paramref name="edge"/> into the sorted edge list (FreeType's <c>af_axis_hints_new_edge</c>).</summary>
    public void InsertEdge(in AhEdge edge, bool topToBottomHinting)
    {
        if (EdgeCount == Edges.Length)
        {
            Array.Resize(ref Edges, Edges.Length * 2);
        }
        var edges = Edges;
        edges[EdgeCount++] = edge;
        if (EdgeCount == 1)
        {
            return;
        }
        int ix = EdgeCount - 1;
        while (ix > 0)
        {
            int prevIx = ix - 1;
            short prevFpos = edges[prevIx].Fpos;
            if ((topToBottomHinting && prevFpos > edge.Fpos) || (!topToBottomHinting && prevFpos < edge.Fpos))
            {
                break;
            }
            // Edges with the same position and minor direction come before those with the major direction.
            if (prevFpos == edge.Fpos && edge.Dir == MajorDir)
            {
                break;
            }
            edges[ix] = edges[prevIx];
            ix--;
        }
        edges[ix] = edge;
    }

    /// <summary>Links a segment into an edge's circular segment list.</summary>
    public void AppendSegmentToEdge(int segmentIx, int edgeIx)
    {
        ref AhEdge edge = ref Edges[edgeIx];
        int firstIx = edge.FirstIx;
        int lastIx = edge.LastIx;
        edge.LastIx = (ushort)segmentIx;
        Segments[segmentIx].EdgeNextIx = firstIx;
        Segments[lastIx].EdgeNextIx = segmentIx;
    }
}
