// Port of hb-sanitize.hh (hb_sanitize_context_t) for the OpenType tables that HarfBuzz sanitizes at
// load: a table whose sanitize fails reads as empty (15.2 never edits, so there is no neutering).
// Positions are byte offsets into Data (the table blob).
namespace HarfBuzz.OT;

internal ref struct Sanitizer
{
    public const int MaxOpsFactor = 64; // HB_SANITIZE_MAX_OPS_FACTOR
    public const int MaxOpsMin = 16384; // HB_SANITIZE_MAX_OPS_MIN
    public const int MaxOpsMax = 0x3FFFFFFF; // HB_SANITIZE_MAX_OPS_MAX
    public const int MaxSubtables = 0x4000; // HB_SANITIZE_MAX_SUBTABLES

    public readonly ReadOnlySpan<byte> Data;
    public long Start;
    public long End;
    public int MaxOps;
    public int SubtablesVisited;
    public int RecursionDepth;
    public readonly uint NumGlyphs;

    /// <summary><c>lazy_some_gpos</c>: the layout accelerator defers some GPOS checks to apply time.</summary>
    public bool LazySomeGpos;

    public Sanitizer(ReadOnlySpan<byte> data, uint numGlyphs = 65536)
    {
        Data = data;
        Start = 0;
        End = data.Length;
        NumGlyphs = numGlyphs;
        // start_processing
        long m = (long)data.Length * MaxOpsFactor;
        MaxOps = m > uint.MaxValue ? MaxOpsMax : (int)Math.Clamp(m, MaxOpsMin, MaxOpsMax);
    }

    public readonly long Length => End - Start;

    public readonly byte U8(long p) => (ulong)p <= int.MaxValue ? R.U8(Data, (int)p) : (byte)0;

    public readonly ushort U16(long p) => (ulong)p <= int.MaxValue ? R.U16(Data, (int)p) : (ushort)0;

    public readonly short I16(long p) => (short)U16(p);

    public readonly uint U24(long p) => (ulong)p <= int.MaxValue ? R.U24(Data, (int)p) : 0u;

    public readonly uint U32(long p) => (ulong)p <= int.MaxValue ? R.U32(Data, (int)p) : 0u;

    /// <summary><c>check_range (base, len)</c>: in range, and spends <paramref name="len"/> ops.</summary>
    public bool CheckRange(long p, long len)
    {
        bool ok = (ulong)(p - Start) <= (ulong)Length && len >= 0 && End - p >= len;
        if (!ok)
        {
            return false;
        }
        long ops = MaxOps - len;
        MaxOps = ops < int.MinValue ? int.MinValue : (int)ops;
        return MaxOps > 0;
    }

    /// <summary><c>check_range (base, a, b)</c> with the 32-bit overflow check.</summary>
    public bool CheckRange(long p, long a, long b)
    {
        long m = a * b;
        return a >= 0 && b >= 0 && m <= uint.MaxValue && CheckRange(p, m);
    }

    /// <summary><c>check_array (base, len)</c> of <paramref name="itemSize"/>-byte items.</summary>
    public bool CheckArray(long p, long count, int itemSize) => CheckRange(p, count, itemSize);

    /// <summary><c>check_struct</c> (64-bit build): only the end point is checked, no ops are spent.</summary>
    public readonly bool CheckStruct(long p, int minSize) => (ulong)(p + minSize - Start) <= (ulong)Length && p >= Start;

    /// <summary><c>check_ops</c>.</summary>
    public bool CheckOps(long count)
    {
        if (MaxOps < 0 || count >= MaxOps)
        {
            MaxOps = -1;
            return false;
        }
        MaxOps -= (int)count;
        return true;
    }

    /// <summary><c>visit_subtables</c>.</summary>
    public bool VisitSubtables(int count)
    {
        SubtablesVisited += count;
        return SubtablesVisited < MaxSubtables;
    }

    /// <summary><c>OffsetTo::sanitize_shallow</c>: the offset field itself is readable.</summary>
    public readonly bool CheckOffset(long p, int size) => CheckStruct(p, size);

    /// <summary><c>hb_sanitize_with_object_t</c>: limits checks to [start, start + length).</summary>
    public void SetObject(long start, long length)
    {
        ResetObject();
        if (start < Start || End <= start)
        {
            Start = End = 0;
            return;
        }
        Start = start;
        End = start + Math.Min(End - start, length);
    }

    public void ResetObject()
    {
        Start = 0;
        End = Data.Length;
    }
}
