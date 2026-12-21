// Port of swash 0.2.10 internal/var.rs (Fvar axes, VarAxis::normalized_coord, adjust_axis) and of
// read-fonts 0.37 tables/avar.rs (SegmentMaps::apply): the normalized coordinates swash's
// Variations::normalized_coords gives GPUI for design-space settings, which the hinters receive.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting;

/// <summary>Normalized variation coordinates (2.14) computed exactly as swash does.</summary>
internal static class HintingCoords
{
    private const int MaxAxes = 32;
    private const int One = 0x10000;

    /// <summary>
    /// swash's <c>normalized_coords(settings)</c> for <paramref name="face"/>'s variation settings: one coordinate per
    /// fvar axis (at most 32), zero for axes without a setting. Returns an empty array for faces without settings.
    /// </summary>
    public static short[] Compute(FontFace face)
    {
        ReadOnlySpan<Variation> settings = face.Variations;
        if (settings.IsEmpty)
        {
            return [];
        }
        var tables = new SfntTables(face);
        var fvar = tables.Get("fvar").Span;
        var avar = tables.Get("avar").Span;
        bool hasAvar = !avar.IsEmpty;
        int axisOffset = fvar.Length >= 6 ? U16(fvar, 4) : 0;
        int axisCount = fvar.Length >= 10 ? U16(fvar, 8) : 0;
        int axisSize = fvar.Length >= 12 ? U16(fvar, 10) : 0;
        int len = Math.Min(axisCount, MaxAxes);
        var coords = new short[len];
        foreach (Variation setting in settings)
        {
            for (int i = 0; i < len; i++)
            {
                int at = axisOffset + i * axisSize;
                // The Variations iterator stops at the first axis that cannot be read.
                if (at + 20 > fvar.Length)
                {
                    break;
                }
                if (U32(fvar, at) == setting.Tag.Value)
                {
                    coords[i] = NormalizedCoord(FromF32(setting.Value), (int)U32(fvar, at + 4), (int)U32(fvar, at + 8), (int)U32(fvar, at + 12), hasAvar, avar, i);
                }
            }
        }
        return coords;
    }

    /// <summary>swash's <c>Fixed::from_f32</c>: <c>(x * 65536 + 0.5) as i32</c> in single precision.</summary>
    private static int FromF32(float x) => TrueType.TtOutlines.FloatToIntSaturating(x * 65536f + 0.5f);

    /// <summary><c>VarAxis::normalized_coord</c>.</summary>
    private static short NormalizedCoord(int value, int min, int def, int max, bool hasAvar, ReadOnlySpan<byte> avar, int axis)
    {
        if (value < min)
        {
            value = min;
        }
        else if (value > max)
        {
            value = max;
        }
        if (value < def)
        {
            value = unchecked(-Div(unchecked(def - value), unchecked(def - min)));
        }
        else if (value > def)
        {
            value = Div(unchecked(value - def), unchecked(max - def));
        }
        else
        {
            value = 0;
        }
        value = Math.Max(Math.Min(value, One), -One);
        if (hasAvar && TryAdjustAxis(avar, axis, value, out int adjusted))
        {
            value = adjusted;
        }
        return unchecked((short)((value + 2) >> 2));
    }

    /// <summary>swash's fixed-point <c>div</c> (truncating the sign like FreeType's FT_DivFix).</summary>
    private static int Div(int a, int b)
    {
        int s = 1;
        if (a < 0)
        {
            a = unchecked(-a);
            s = -1;
        }
        if (b < 0)
        {
            b = unchecked(-b);
            s = -s;
        }
        uint q = b == 0 ? 0x7FFFFFFFu : (uint)((((ulong)(uint)a << 16) + ((ulong)(uint)b >> 1)) / (uint)b);
        return s < 0 ? unchecked(-(int)q) : unchecked((int)q);
    }

    /// <summary>swash's <c>adjust_axis</c>: read-fonts' <c>Avar</c> segment map of <paramref name="axis"/>, applied.</summary>
    private static bool TryAdjustAxis(ReadOnlySpan<byte> avar, int axis, int coord, out int result)
    {
        result = coord;
        // Avar::read: version, reserved, axis count, then the segment maps (each must fit).
        if (avar.Length < 8)
        {
            return false;
        }
        int axisCount = U16(avar, 6);
        int p = 8;
        int mapAt = -1, mapCount = 0;
        for (int i = 0; i < axisCount; i++)
        {
            if (p + 2 > avar.Length)
            {
                return false;
            }
            int count = U16(avar, p);
            if (p + 2 + count * 4 > avar.Length)
            {
                return false;
            }
            if (i == axis)
            {
                mapAt = p + 2;
                mapCount = count;
            }
            p += 2 + count * 4;
        }
        if ((ushort)U16(avar, 0) >= 2 && p + 8 > avar.Length)
        {
            // Version 2 adds the axis index map and variation store offsets.
            return false;
        }
        if (mapAt < 0)
        {
            return false;
        }
        result = Apply(avar.Slice(mapAt, mapCount * 4), coord);
        return true;
    }

    private static int From(ReadOnlySpan<byte> maps, int i) => I16(maps, i * 4) * 4;

    private static int To(ReadOnlySpan<byte> maps, int i) => I16(maps, i * 4 + 2) * 4;

    /// <summary>read-fonts' <c>SegmentMaps::apply</c> (HarfBuzz's extended avar behavior).</summary>
    private static int Apply(ReadOnlySpan<byte> maps, int coord)
    {
        int len = maps.Length / 4;
        if (len < 2)
        {
            return len == 0 ? coord : unchecked(coord - From(maps, 0) + To(maps, 0));
        }
        int start = 0, end = len;
        if (From(maps, start) == -One && To(maps, start) == -One && From(maps, start + 1) == -One)
        {
            start++;
        }
        if (From(maps, end - 1) == One && To(maps, end - 1) == One && From(maps, end - 2) == One)
        {
            end--;
        }
        int i = start;
        while (i < end && coord != From(maps, i))
        {
            i++;
        }
        if (i < end)
        {
            int j = i;
            while (j + 1 < end && coord == From(maps, j + 1))
            {
                j++;
            }
            if (i == j)
            {
                return To(maps, i);
            }
            if (i + 2 == j)
            {
                return To(maps, i + 1);
            }
            if (coord < 0)
            {
                return To(maps, j);
            }
            if (coord > 0)
            {
                return To(maps, i);
            }
            int ti = To(maps, i), tj = To(maps, j);
            return Math.Abs(ti) <= Math.Abs(tj) ? ti : tj;
        }
        int k = start;
        while (k < end && coord >= From(maps, k))
        {
            k++;
        }
        if (k == 0)
        {
            return unchecked(coord - From(maps, 0) + To(maps, 0));
        }
        if (k == end)
        {
            return unchecked(coord - From(maps, end - 1) + To(maps, end - 1));
        }
        int bf = From(maps, k - 1), bt = To(maps, k - 1), af = From(maps, k), at = To(maps, k);
        return unchecked(bt + HintMath.MulDiv(unchecked(at - bt), unchecked(coord - bf), unchecked(af - bf)));
    }
}
