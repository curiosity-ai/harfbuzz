// Port of the TupleVariationData primitives of hb-ot-var-common.hh shared by gvar/cvar reading (OT/Glyf.cs) and
// the instancer (Subset/Var): TupleVariationData::decompile_points, TupleValues::decompile and
// TupleVariationHeader::calculate_scalar.
using System.Numerics;

namespace HarfBuzz.OT;

internal static class TupleVariationData
{
    public const int EmbeddedPeakTuple = 0x8000, IntermediateRegion = 0x4000, PrivatePointNumbers = 0x2000, TupleIndexMask = 0x0FFF;
    public const int SharedPointNumbers = 0x8000, CountMask = 0x0FFF;

    /// <summary><c>decompile_points</c>: packed point numbers (an empty list means all points); a run past the count fails.</summary>
    public static bool DecompilePoints(ReadOnlySpan<byte> d, ref int p, List<int> points)
    {
        points.Clear();
        if (p >= d.Length)
        {
            return false;
        }
        int count = d[p++];
        if ((count & 0x80) != 0)
        {
            if (p >= d.Length)
            {
                return false;
            }
            count = ((count & 0x7F) << 8) | d[p++];
        }
        int n = 0;
        while (points.Count < count)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x7F) + 1;
            if (points.Count + run > count)
            {
                return false;
            }
            bool words = (control & 0x80) != 0;
            for (int j = 0; j < run && points.Count < count; j++)
            {
                if (p + (words ? 2 : 1) > d.Length)
                {
                    return false;
                }
                n += words ? R.U16(d, p) : d[p];
                p += words ? 2 : 1;
                points.Add(n);
            }
        }
        return true;
    }

    /// <summary>
    /// <c>TupleValues::decompile</c> of <paramref name="deltas"/>.Length packed values (no consume_all); values before
    /// <paramref name="start"/> are decoded but not stored. A run past the count fails.
    /// </summary>
    public static bool DecompileDeltas<T>(ReadOnlySpan<byte> d, ref int p, Span<T> deltas, int start = 0)
        where T : INumberBase<T>
    {
        int i = 0;
        while (i < deltas.Length)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x3F) + 1;
            if (i + run > deltas.Length)
            {
                return false;
            }
            int size = (control & 0xC0) switch
            {
                0x80 => 0,
                0x40 => 2,
                0xC0 => 4,
                _ => 1,
            };
            if (p + ((long)run * size) > d.Length)
            {
                return false;
            }
            for (int j = 0; j < run && i < deltas.Length; j++, i++)
            {
                int v = size switch
                {
                    0 => 0,
                    1 => (sbyte)d[p],
                    2 => R.I16(d, p),
                    _ => R.I32(d, p),
                };
                p += size;
                if (i >= start)
                {
                    deltas[i] = T.CreateTruncating(v);
                }
            }
        }
        return true;
    }

    /// <summary><c>TupleVariationHeader::calculate_scalar</c> over the peak (and intermediate start/end) tuples.</summary>
    public static float CalculateScalar(ReadOnlySpan<byte> peak, ReadOnlySpan<byte> start, ReadOnlySpan<byte> end, bool intermediate,
        ReadOnlySpan<int> coords, int axisCount)
    {
        float scalar = 1f;
        for (int i = 0; i < axisCount; i++)
        {
            int v = i < coords.Length ? coords[i] : 0;
            int p = R.I16(peak, i * 2);
            if (p == 0)
            {
                continue;
            }
            // A zero coordinate on a peaked axis zeroes the tuple, before the intermediate region is looked at.
            if (v == 0)
            {
                return 0f;
            }
            if (v == p)
            {
                continue;
            }
            if (intermediate)
            {
                int s = R.I16(start, i * 2), e = R.I16(end, i * 2);
                if (s > p || p > e || (s < 0 && e > 0 && p != 0))
                {
                    continue;
                }
                if (v < s || v > e)
                {
                    return 0f;
                }
                if (v < p)
                {
                    if (p != s)
                    {
                        scalar *= (float)(v - s) / (p - s);
                    }
                }
                else if (p != e)
                {
                    scalar *= (float)(e - v) / (e - p);
                }
            }
            else if (v < Math.Min(0, p) || v > Math.Max(0, p))
            {
                return 0f;
            }
            else
            {
                scalar *= (float)v / p;
            }
        }
        return scalar;
    }
}
