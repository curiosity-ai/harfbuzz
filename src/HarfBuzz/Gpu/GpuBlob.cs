// Port of the recyclable output blobs of hb-gpu (hb_blob_t::recycle_* in hb-blob.hh, as
// hb_gpu_draw_encode / hb_gpu_paint_encode use them).
using System.Runtime.InteropServices;

namespace HarfBuzz.Gpu;

/// <summary>One RGBA16I texel of an encoded hb-gpu blob (8 bytes, in host byte order like HarfBuzz's).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct GpuTexel(short R, short G, short B, short A);

/// <summary>
/// An encoded glyph from <see cref="GpuDraw.Encode(out GlyphExtents)"/> or
/// <see cref="GpuPaint.Encode(out GlyphExtents)"/>: an array of RGBA16I texels to upload into a
/// texture buffer at some texel offset. <see cref="Empty"/> means "nothing to render".
/// Hand a blob back to its encoder's <c>RecycleBlob</c> once uploaded to reuse its memory; do not
/// read it afterwards.
/// </summary>
public sealed class GpuBlob
{
    private byte[] _buffer;

    private GpuBlob(byte[] buffer, int length, bool recyclable)
    {
        _buffer = buffer;
        Length = length;
        Recyclable = recyclable;
    }

    /// <summary>The empty blob (<c>hb_blob_get_empty</c>): a glyph without ink.</summary>
    public static GpuBlob Empty { get; } = new([], 0, recyclable: false);

    /// <summary>Length in bytes, a multiple of 8.</summary>
    public int Length { get; private set; }

    /// <summary>Number of 8-byte texels.</summary>
    public int TexelCount => Length / 8;

    /// <summary>The encoded bytes.</summary>
    public ReadOnlySpan<byte> Data => _buffer.AsSpan(0, Length);

    /// <summary>The encoded texels.</summary>
    public ReadOnlySpan<GpuTexel> Texels => MemoryMarshal.Cast<byte, GpuTexel>(Data);

    internal bool Recyclable { get; }

    /// <summary>A copy of the bytes.</summary>
    public byte[] ToArray() => Data.ToArray();

    /// <summary><c>recycle_acquire</c>: a buffer of at least <paramref name="needed"/> bytes, reusing <paramref name="recycled"/>'s.</summary>
    internal static byte[] Acquire(GpuBlob? recycled, int needed)
    {
        if (recycled is not null)
        {
            if (recycled._buffer.Length >= needed)
            {
                return recycled._buffer;
            }
            // Grow with a 1.5x ramp to amortize repeated growth.
            long grown = needed + (long)(needed / 2);
            return new byte[grown > Array.MaxLength ? needed : (int)grown];
        }
        return new byte[needed];
    }

    /// <summary><c>recycle_finalize</c>: wraps <paramref name="buffer"/>, updating <paramref name="recycled"/> when there is one.</summary>
    internal static GpuBlob Finalize(byte[] buffer, int length, GpuBlob? recycled)
    {
        if (recycled is not null)
        {
            recycled._buffer = buffer;
            recycled.Length = length;
            return recycled;
        }
        return new GpuBlob(buffer, length, recyclable: true);
    }

    /// <summary><c>recycle_stash</c>: the blob to keep for the next encode (the empty singleton is dropped).</summary>
    internal static GpuBlob? Stash(GpuBlob? blob) => blob is { Recyclable: true } ? blob : null;
}
