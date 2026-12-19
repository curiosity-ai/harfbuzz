// Port of skrifa 0.40 outline/glyf/hint/{error,graphics,round,zone,definition,cow_slice,value_stack,
// projection}.rs: the TrueType interpreter's state.
using System.Runtime.CompilerServices;

namespace HarfBuzz.Raster.Hinting.TrueType;

internal enum HintErrorKind : byte
{
    UnexpectedEndOfBytecode,
    UnhandledOpcode,
    DefinitionInGlyphProgram,
    NestedDefinition,
    DefinitionTooLarge,
    TooManyDefinitions,
    InvalidDefinition,
    ValueStackOverflow,
    ValueStackUnderflow,
    CallStackOverflow,
    CallStackUnderflow,
    InvalidStackValue,
    InvalidPointIndex,
    InvalidPointRange,
    InvalidContourIndex,
    InvalidCvtIndex,
    InvalidStorageIndex,
    DivideByZero,
    InvalidZoneIndex,
    NegativeLoopCounter,
    InvalidJump,
    ExceededExecutionBudget,
}

/// <summary>
/// An error that stops a TrueType program, like skrifa's <c>HintError</c>. As in skrifa, the outline
/// keeps whatever the program did before the error; only bad fonts raise it.
/// </summary>
internal sealed class HintException(HintErrorKind kind) : Exception(kind.ToString())
{
    public HintErrorKind Kind { get; } = kind;
}

/// <summary>A point in 26.6 (scaled) or font units (unscaled).</summary>
internal struct TtPoint(int x, int y)
{
    public int X = x;
    public int Y = y;
}

internal enum CoordAxis : byte
{
    Both,
    X,
    Y,
}

internal enum ZonePointer : byte
{
    Twilight = 0,
    Glyph = 1,
}

internal enum RoundMode : byte
{
    Grid,
    HalfGrid,
    DoubleGrid,
    DownToGrid,
    UpToGrid,
    Off,
    Super,
    Super45,
}

/// <summary>Point flag bits (read-fonts' <c>PointFlags</c> and <c>PointMarker</c>).</summary>
internal static class PointFlag
{
    public const byte OnCurve = 0x01;
    public const byte WeakInterpolation = 0x02;
    public const byte HasDelta = 0x04;
    public const byte TouchedX = 0x10;
    public const byte TouchedY = 0x20;
    public const byte Touched = TouchedX | TouchedY;

    public static byte Marker(CoordAxis axis) => axis switch
    {
        CoordAxis.Both => Touched,
        CoordAxis.X => TouchedX,
        CoordAxis.Y => TouchedY,
    };
}

internal struct RoundState
{
    public RoundMode Mode;
    public int Threshold;
    public int Phase;
    public int Period;

    public static RoundState Default => new() { Mode = RoundMode.Grid, Threshold = 0, Phase = 0, Period = 64 };

    public readonly int Round(int distance)
    {
        switch (Mode)
        {
            case RoundMode.HalfGrid:
                return distance >= 0 ? Math.Max(HintMath.Floor(distance) + 32, 0) : Math.Min(-(HintMath.Floor(-distance) + 32), 0);
            case RoundMode.Grid:
                return distance >= 0 ? Math.Max(HintMath.Round(distance), 0) : Math.Min(-HintMath.Round(-distance), 0);
            case RoundMode.DoubleGrid:
                return distance >= 0 ? Math.Max(HintMath.RoundPad(distance, 32), 0) : Math.Min(-HintMath.RoundPad(-distance, 32), 0);
            case RoundMode.DownToGrid:
                return distance >= 0 ? Math.Max(HintMath.Floor(distance), 0) : Math.Min(-HintMath.Floor(-distance), 0);
            case RoundMode.UpToGrid:
                return distance >= 0 ? Math.Max(HintMath.Ceil(distance), 0) : Math.Min(-HintMath.Ceil(-distance), 0);
            case RoundMode.Super:
                if (distance >= 0)
                {
                    int val = ((distance + (Threshold - Phase)) & -Period) + Phase;
                    return val < 0 ? Phase : val;
                }
                else
                {
                    int val = -(((Threshold - Phase) - distance) & -Period) - Phase;
                    return val > 0 ? -Phase : val;
                }
            case RoundMode.Super45:
                if (distance >= 0)
                {
                    int val = (((distance + (Threshold - Phase)) / Period) * Period) + Phase;
                    return val < 0 ? Phase : val;
                }
                else
                {
                    int val = -((((Threshold - Phase) - distance) / Period) * Period) - Phase;
                    return val > 0 ? -Phase : val;
                }
            case RoundMode.Off:
                return distance;
        }
        return distance;
    }
}

/// <summary>Graphics state that survives from the control value program to glyph programs.</summary>
internal struct RetainedGraphicsState
{
    public bool AutoFlip;
    public int ControlValueCutin;
    public ushort DeltaBase;
    public ushort DeltaShift;
    public byte InstructControl;
    public int MinDistance;
    public bool ScanControl;
    public int ScanType;
    public int SingleWidthCutin;
    public int SingleWidth;
    public HintingTarget Target;
    public int Scale;
    public int Ppem;
    public bool IsRotated;
    public bool IsStretched;

    public static RetainedGraphicsState Default => new()
    {
        AutoFlip = true,
        ControlValueCutin = 68,
        DeltaBase = 9,
        DeltaShift = 3,
        InstructControl = 0,
        MinDistance = 64,
        ScanControl = false,
        ScanType = 0,
        SingleWidthCutin = 0,
        SingleWidth = 0,
        Target = new HintingTarget(true, SmoothMode.Normal, true, false),
        Scale = 0,
        Ppem = 0,
    };

    public static RetainedGraphicsState Create(int scale, int ppem, HintingTarget target)
    {
        var state = Default;
        state.Scale = scale;
        state.Ppem = ppem;
        state.Target = target;
        return state;
    }
}

/// <summary>
/// A zone: the glyph's points or the twilight points. The arrays are shared scratch buffers; this zone
/// covers <see cref="Count"/> points of <see cref="Points"/>/<see cref="Flags"/> from
/// <see cref="Base"/> and of <see cref="Original"/> from 0, like skrifa's slices.
/// </summary>
internal sealed class TtZone
{
    public TtPoint[] Unscaled = [];
    public int UnscaledCount;
    public TtPoint[] Original = [];
    public TtPoint[] Points = [];
    public byte[] Flags = [];
    public int Base;
    public int Count;
    public ushort[] Contours = [];
    public int ContourBase;
    public int ContourCount;

    public void Set(TtPoint[] unscaled, int unscaledCount, TtPoint[] original, TtPoint[] points, byte[] flags, int pointBase, int count, ushort[] contours, int contourBase, int contourCount)
    {
        Unscaled = unscaled;
        UnscaledCount = unscaledCount;
        Original = original;
        Points = points;
        Flags = flags;
        Base = pointBase;
        Count = count;
        Contours = contours;
        ContourBase = contourBase;
        ContourCount = contourCount;
    }

    public void Clear() => Set([], 0, [], [], [], 0, 0, [], 0, 0);

    private static HintException BadPoint() => new(HintErrorKind.InvalidPointIndex);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Check(long index)
    {
        if ((ulong)index >= (ulong)Count)
        {
            throw BadPoint();
        }
        return (int)index;
    }

    public TtPoint Point(long index) => Points[Base + Check(index)];

    public ref TtPoint PointRef(long index) => ref Points[Base + Check(index)];

    public TtPoint GetOriginal(long index) => Original[Check(index)];

    public ref TtPoint OriginalRef(long index) => ref Original[Check(index)];

    public TtPoint GetUnscaled(long index) => (ulong)index < (ulong)UnscaledCount ? Unscaled[index] : default;

    public int Contour(long index)
    {
        if ((ulong)index >= (ulong)ContourCount)
        {
            throw new HintException(HintErrorKind.InvalidContourIndex);
        }
        return Contours[ContourBase + (int)index];
    }

    public void Touch(long index, CoordAxis axis) => Flags[Base + Check(index)] |= PointFlag.Marker(axis);

    public void Untouch(long index, CoordAxis axis) => Flags[Base + Check(index)] &= (byte)~PointFlag.Marker(axis);

    public bool IsTouched(long index, CoordAxis axis) => (Flags[Base + Check(index)] & PointFlag.Marker(axis)) != 0;

    public void FlipOnCurve(long index) => Flags[Base + Check(index)] ^= PointFlag.OnCurve;

    public void SetOnCurve(long start, long end, bool on)
    {
        if (start < 0 || end < start || end > Count)
        {
            throw new HintException(HintErrorKind.InvalidPointRange);
        }
        for (long i = start; i < end; i++)
        {
            if (on)
            {
                Flags[Base + i] |= PointFlag.OnCurve;
            }
            else
            {
                Flags[Base + i] &= unchecked((byte)~PointFlag.OnCurve);
            }
        }
    }

    public void Iup(CoordAxis axis)
    {
        int point = 0;
        for (int i = 0; i < ContourCount; i++)
        {
            int endPoint = Contour(i);
            int firstPoint = point;
            if (endPoint >= Count)
            {
                endPoint = Count - 1;
            }
            while (point <= endPoint && !IsTouched(point, axis))
            {
                point++;
            }
            if (point <= endPoint)
            {
                int firstTouched = point;
                int curTouched = point;
                point++;
                while (point <= endPoint)
                {
                    if (IsTouched(point, axis))
                    {
                        IupInterpolate(axis, curTouched + 1, point - 1, curTouched, point);
                        curTouched = point;
                    }
                    point++;
                }
                if (curTouched == firstTouched)
                {
                    IupShift(axis, firstPoint, endPoint, curTouched);
                }
                else
                {
                    IupInterpolate(axis, curTouched + 1, endPoint, curTouched, firstTouched);
                    if (firstTouched > 0)
                    {
                        IupInterpolate(axis, firstPoint, firstTouched - 1, curTouched, firstTouched);
                    }
                }
            }
        }
    }

    private void IupShift(CoordAxis axis, int p1, int p2, int p)
    {
        if (p1 > p2 || p1 > p || p > p2)
        {
            return;
        }
        if (p2 >= Count)
        {
            throw new HintException(HintErrorKind.InvalidPointRange);
        }
        if (axis == CoordAxis.X)
        {
            int delta = Point(p).X - GetOriginal(p).X;
            if (delta != 0)
            {
                for (int i = p1; i <= p2; i++)
                {
                    if (i != p)
                    {
                        Points[Base + i].X += delta;
                    }
                }
            }
        }
        else
        {
            int delta = Point(p).Y - GetOriginal(p).Y;
            if (delta != 0)
            {
                for (int i = p1; i <= p2; i++)
                {
                    if (i != p)
                    {
                        Points[Base + i].Y += delta;
                    }
                }
            }
        }
    }

    private void IupInterpolate(CoordAxis axis, int p1, int p2, int ref1, int ref2)
    {
        if (p1 > p2)
        {
            return;
        }
        int maxPoints = Count;
        if (ref1 >= maxPoints || ref2 >= maxPoints)
        {
            return;
        }
        bool x = axis == CoordAxis.X;
        int orus1 = Coord(GetUnscaled(ref1), x);
        int orus2 = Coord(GetUnscaled(ref2), x);
        if (orus1 > orus2)
        {
            (orus1, orus2) = (orus2, orus1);
            (ref1, ref2) = (ref2, ref1);
        }
        int org1 = Coord(GetOriginal(ref1), x);
        int org2 = Coord(GetOriginal(ref2), x);
        int cur1 = Coord(Point(ref1), x);
        int cur2 = Coord(Point(ref2), x);
        int delta1 = cur1 - org1;
        int delta2 = cur2 - org2;
        // skrifa slices original, unscaled and points over p1..=p2; all three must be long enough.
        if (p2 >= Count || p2 >= UnscaledCount)
        {
            throw new HintException(HintErrorKind.InvalidPointRange);
        }
        if (cur1 == cur2 || orus1 == orus2)
        {
            for (int i = p1; i <= p2; i++)
            {
                int a = Coord(Original[i], x);
                int value = a <= org1 ? a + delta1 : a >= org2 ? a + delta2 : cur1;
                SetCoord(ref Points[Base + i], x, value);
            }
        }
        else
        {
            int scale = HintMath.Div(cur2 - cur1, orus2 - orus1);
            for (int i = p1; i <= p2; i++)
            {
                int a = Coord(Original[i], x);
                int value = a <= org1 ? a + delta1 : a >= org2 ? a + delta2 : cur1 + HintMath.Mul(Coord(Unscaled[i], x) - orus1, scale);
                SetCoord(ref Points[Base + i], x, value);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Coord(TtPoint p, bool x) => x ? p.X : p.Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetCoord(ref TtPoint p, bool x, int value)
    {
        if (x)
        {
            p.X = value;
        }
        else
        {
            p.Y = value;
        }
    }
}

internal enum TtProgram : byte
{
    Font = 0,
    ControlValue = 1,
    Glyph = 2,
}

/// <summary>A function or instruction definition (a code range in one of the programs).</summary>
internal struct Definition
{
    public uint Start;
    public uint End;
    public int Key;
    public TtProgram Program;
    public bool IsActive;

    public static Definition Create(TtProgram program, int start, int end, int key) =>
        new() { Program = program, Start = (uint)start, End = (uint)end, Key = key, IsActive = true };
}

/// <summary>skrifa's <c>DefinitionMap</c>: mutable while running fpgm/prep, read-only in glyph programs.</summary>
internal struct DefinitionMap
{
    public Definition[] Defs;
    public int Count;
    public bool IsMutable;

    public readonly ref Definition Allocate(int key)
    {
        if (!IsMutable)
        {
            throw new HintException(HintErrorKind.DefinitionInGlyphProgram);
        }
        int ix;
        if ((uint)key < (uint)Count && (!Defs[key].IsActive || Defs[key].Key == key))
        {
            ix = key;
        }
        else
        {
            int lastInactive = -1;
            for (int i = Count - 1; i >= 0; i--)
            {
                ref Definition def = ref Defs[i];
                if (def.IsActive)
                {
                    if (def.Key == key)
                    {
                        lastInactive = i;
                        break;
                    }
                }
                else if (lastInactive < 0)
                {
                    lastInactive = i;
                }
            }
            if (lastInactive < 0)
            {
                throw new HintException(HintErrorKind.TooManyDefinitions);
            }
            ix = lastInactive;
        }
        Defs[ix] = Definition.Create(TtProgram.Font, 0, 0, key);
        return ref Defs[ix];
    }

    public readonly bool TryGet(int key, out Definition definition)
    {
        if ((uint)key < (uint)Count && Defs[key].IsActive && Defs[key].Key == key)
        {
            definition = Defs[key];
            return true;
        }
        for (int i = Count - 1; i >= 0; i--)
        {
            if (Defs[i].IsActive && Defs[i].Key == key)
            {
                definition = Defs[i];
                return true;
            }
        }
        definition = default;
        return false;
    }

    public readonly void Reset()
    {
        if (IsMutable)
        {
            Defs.AsSpan(0, Count).Clear();
        }
    }
}

/// <summary>skrifa's <c>CowSlice</c>: reads the instance's values until the first write, which copies them.</summary>
internal struct CowSlice
{
    public int[] Data;
    public int[] Mut;
    public int Length;
    public bool UseMut;

    public static CowSlice NewMut(int[] data, int length) => new() { Data = [], Mut = data, Length = length, UseMut = true };

    public static CowSlice New(int[] data, int[] mut, int length) => new() { Data = data, Mut = mut, Length = length, UseMut = false };

    public readonly bool TryGet(long index, out int value)
    {
        if ((ulong)index < (ulong)Length)
        {
            value = UseMut ? Mut[index] : Data[index];
            return true;
        }
        value = 0;
        return false;
    }

    public bool TrySet(long index, int value)
    {
        if (!UseMut)
        {
            Data.AsSpan(0, Length).CopyTo(Mut);
            UseMut = true;
        }
        if ((ulong)index >= (ulong)Length)
        {
            return false;
        }
        Mut[index] = value;
        return true;
    }
}
