// Port of OT::Layout::SmallTypes / MediumTypes (hb-ot-dual.hh): the field sizes of the 16-bit layout subtable
// formats and of their beyond-64k (24-bit glyph id) counterparts. Code that reads both is generic over
// ILayoutTypes, which the JIT specializes per struct, as C++ instantiates the Types templates.
using System.Runtime.CompilerServices;

namespace HarfBuzz.OT.Layout;

internal interface ILayoutTypes
{
    /// <summary><c>Types::size</c>: the size of a glyph id, of <c>Types::HBUINT</c> and of <c>Types::Offset</c>.</summary>
    static abstract int Size { get; }

    /// <summary>The size of <c>Types::LOffset</c> (the long offsets of subtable headers): 2 or 4.</summary>
    static abstract int LSize { get; }

    /// <summary>Reads a <c>Types::HBUINT</c> / <c>Types::HBGlyphID</c> / <c>Types::Offset</c>.</summary>
    static abstract uint U(ReadOnlySpan<byte> t, int o);

    /// <summary>Reads a <c>Types::LOffset</c>.</summary>
    static abstract uint LU(ReadOnlySpan<byte> t, int o);
}

/// <summary><c>OT::Layout::SmallTypes</c>: the 16-bit formats.</summary>
internal readonly struct SmallTypes : ILayoutTypes
{
    public static int Size => 2;

    public static int LSize => 2;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U(ReadOnlySpan<byte> t, int o) => R.U16(t, o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint LU(ReadOnlySpan<byte> t, int o) => R.U16(t, o);
}

/// <summary><c>OT::Layout::MediumTypes</c>: the beyond-64k formats (24-bit glyph ids, counts and offsets, 32-bit long offsets).</summary>
internal readonly struct MediumTypes : ILayoutTypes
{
    public static int Size => 3;

    public static int LSize => 4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U(ReadOnlySpan<byte> t, int o) => R.U24(t, o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint LU(ReadOnlySpan<byte> t, int o) => R.U32(t, o);
}

internal static class LT
{
    /// <summary>Resolves a <c>Types::OffsetTo</c> at <paramref name="baseOffset"/> + <paramref name="at"/>: 0 when null (or the base is).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Off<T>(ReadOnlySpan<byte> t, int baseOffset, int at)
        where T : ILayoutTypes
    {
        if (baseOffset == 0)
        {
            return 0;
        }
        uint o = T.U(t, baseOffset + at);
        return o == 0 ? 0 : baseOffset + (int)o;
    }

    /// <summary>Resolves a <c>Types::LOffsetTo</c>: 0 when null (or the base is); clamped past the end of the table.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int LOff<T>(ReadOnlySpan<byte> t, int baseOffset, int at)
        where T : ILayoutTypes
    {
        if (baseOffset == 0)
        {
            return 0;
        }
        uint o = T.LU(t, baseOffset + at);
        return o == 0 ? 0 : (int)Math.Min(baseOffset + (long)o, int.MaxValue);
    }

    /// <summary>Reads a value of an array of <paramref name="width"/>-byte (2 or 3) values (a rule's <c>Types::HBUINT</c> inputs).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Value(ReadOnlySpan<byte> t, int o, int width) => width == 2 ? R.U16(t, o) : R.U24(t, o);
}
