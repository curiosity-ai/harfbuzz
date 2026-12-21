// Bounds-checked big-endian reads over untrusted font data. Out-of-range reads return 0, like
// HarfBuzz's Null objects, so malformed tables degrade instead of throwing.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HarfBuzz.OT;

internal static class R
{
    // Each read checks its range once ((uint)o + size <= (uint)d.Length is false for negative o) and then
    // reads without the span indexer's second check; these are on every layout hot path.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte U8(ReadOnlySpan<byte> d, int o) => (uint)o < (uint)d.Length ? d[o] : (byte)0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static sbyte I8(ReadOnlySpan<byte> d, int o) => (sbyte)U8(d, o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort U16(ReadOnlySpan<byte> d, int o) =>
        (ulong)(uint)o + 2 <= (uint)d.Length ? BigEndian16(ref At(d, o)) : (ushort)0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static short I16(ReadOnlySpan<byte> d, int o) => (short)U16(d, o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U24(ReadOnlySpan<byte> d, int o) =>
        (ulong)(uint)o + 3 <= (uint)d.Length ? ((uint)BigEndian16(ref At(d, o)) << 8) | Unsafe.Add(ref At(d, o), 2) : 0u;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U32(ReadOnlySpan<byte> d, int o) =>
        (ulong)(uint)o + 4 <= (uint)d.Length ? BigEndian32(ref At(d, o)) : 0u;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int I32(ReadOnlySpan<byte> d, int o) => (int)U32(d, o);

    /// <summary>A sub-span, empty when out of range.</summary>
    public static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> d, int o, int length) =>
        o >= 0 && length >= 0 && (long)o + length <= d.Length ? d.Slice(o, length) : default;

    /// <summary>The bytes from <paramref name="o"/> to the end, empty when out of range.</summary>
    public static ReadOnlySpan<byte> From(ReadOnlySpan<byte> d, int o) => (uint)o <= (uint)d.Length ? d[o..] : default;

    /// <summary>True when <paramref name="length"/> bytes at <paramref name="o"/> are readable.</summary>
    public static bool Has(ReadOnlySpan<byte> d, int o, long length) => o >= 0 && length >= 0 && o + length <= d.Length;

    // SAFETY: every caller has checked that o is non-negative and that the bytes it reads lie inside d.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte At(ReadOnlySpan<byte> d, int o) => ref Unsafe.Add(ref MemoryMarshal.GetReference(d), (nint)(uint)o);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort BigEndian16(ref byte b)
    {
        ushort v = Unsafe.ReadUnaligned<ushort>(ref b);
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(v) : v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint BigEndian32(ref byte b)
    {
        uint v = Unsafe.ReadUnaligned<uint>(ref b);
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(v) : v;
    }
}
