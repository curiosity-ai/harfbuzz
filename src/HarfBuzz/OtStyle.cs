// Port of hb-style.h / hb-style.cc and the lookup half of hb-ot-stat-table.hh (STAT).
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>Style axes (<c>hb_style_tag_t</c>).</summary>
public enum StyleTag : uint
{
    /// <summary>'ital': 0 upright, 1 italic.</summary>
    Italic = 0x6974616C,
    /// <summary>'opsz': the text size the design is for, in points.</summary>
    OpticalSize = 0x6F70737A,
    /// <summary>'slnt': the slant in counter-clockwise degrees.</summary>
    SlantAngle = 0x736C6E74,
    /// <summary>'Slnt': the slant as a ratio (the tangent of <see cref="SlantAngle"/>, negated).</summary>
    SlantRatio = 0x536C6E74,
    /// <summary>'wdth': the width in percent of normal.</summary>
    Width = 0x77647468,
    /// <summary>'wght': the weight (100–900).</summary>
    Weight = 0x77676874,
}

/// <summary>Font style queries (<c>hb_style_*</c>).</summary>
public static class OtStyle
{
    private static float AngleToRatio(float a) => MathF.Tan(a * -MathF.PI / 180f);

    private static float RatioToAngle(float r) => MathF.Atan(r) * -180f / MathF.PI;

    private static float ApplySyntheticSlant(Font font, StyleTag tag, float value) =>
        tag == StyleTag.SlantAngle && font.SyntheticSlant != 0
            ? RatioToAngle(font.SyntheticSlant + AngleToRatio(value))
            : value;

    /// <summary><c>hb_style_get_value</c>: the font's value on a style axis, from its variation coordinates,
    /// STAT, OS/2, head, post or the 'size' feature.</summary>
    public static float GetValue(Font font, StyleTag tag)
    {
        if (tag == StyleTag.SlantRatio)
        {
            return AngleToRatio(GetValue(font, StyleTag.SlantAngle));
        }
        Face face = font.Face;
        if (OtVar.TryFindAxisInfo(face, new Tag((uint)tag), out OtVarAxisInfo axis))
        {
            ReadOnlySpan<float> design = font.VarCoordsDesign;
            float value = axis.AxisIndex < design.Length ? design[axis.AxisIndex] : axis.DefaultValue;
            return ApplySyntheticSlant(font, tag, value);
        }
        if (tag == StyleTag.OpticalSize && font.Ptem != 0)
        {
            return font.Ptem;
        }
        if (TryGetStatValue(face, (uint)tag, out float stat))
        {
            return ApplySyntheticSlant(font, tag, stat);
        }
        ReadOnlySpan<byte> os2 = face.Ot.Os2;
        ReadOnlySpan<byte> head = face.Head;
        uint macStyle = R.U16(head, 44);
        bool os2HasData = R.U16(os2, 4) != 0 || R.U16(os2, 6) != 0 || R.U16(os2, 64) != 0 || R.U16(os2, 66) != 0;
        switch (tag)
        {
            case StyleTag.Italic:
                return (R.U16(os2, 62) & 1) != 0 || (macStyle & 2) != 0 ? 1 : 0;
            case StyleTag.OpticalSize:
            {
                if (R.U16(os2, 0) >= 5)
                {
                    uint lower = R.U16(os2, 96), upper = R.U16(os2, 98);
                    if (lower < upper && lower >= 1 && lower <= 0xFFFE && upper >= 2 && upper <= 0xFFFF)
                    {
                        return (lower + upper) / 40f;
                    }
                }
                return OtLayoutInfo.TryGetSizeParams(face, out SizeParams size) ? size.DesignSize / 10f : 12f;
            }
            case StyleTag.SlantAngle:
                return ApplySyntheticSlant(font, tag, PostItalicAngle(face));
            case StyleTag.Width:
                return os2HasData
                    ? R.U16(os2, 6) switch
                    {
                        1 => 50f,
                        2 => 62.5f,
                        3 => 75f,
                        4 => 87.5f,
                        6 => 112.5f,
                        7 => 125f,
                        8 => 150f,
                        9 => 200f,
                        _ => 100f,
                    }
                    : (macStyle & 0x20) != 0 ? 75 : (macStyle & 0x40) != 0 ? 125 : 100;
            case StyleTag.Weight:
                return os2HasData ? R.U16(os2, 4) : (macStyle & 1) != 0 ? 700 : 400;
            default:
                return 0;
        }
    }

    /// <summary>post's italicAngle, if post sanitizes.</summary>
    private static float PostItalicAngle(Face face) => R.I32(SanitizedPost(face), 4) / 65536f;

    /// <summary>The post table if it passes <c>post::sanitize</c>, else empty.</summary>
    internal static ReadOnlySpan<byte> SanitizedPost(Face face)
    {
        ReadOnlySpan<byte> t = face.ReferenceTable(Tag.Create("post")).Span;
        if (t.Length < 32)
        {
            return default;
        }
        uint version = R.U32(t, 0);
        bool ok = version is 0x00010000 or 0x00030000
            || (version == 0x00020000 && t.Length >= 34 && t.Length - 34 >= R.U16(t, 32) * 2);
        return ok ? t : default;
    }

    /// <summary><c>STAT::get_value</c> on the sanitized table.</summary>
    private static bool TryGetStatValue(Face face, uint tag, out float value)
    {
        value = 0;
        ReadOnlySpan<byte> t = face.ReferenceTable(Tag.Create("STAT")).Span;
        if (!SanitizeStat(t))
        {
            return false;
        }
        int designAxisCount = R.U16(t, 6);
        int axes = (int)R.U32(t, 8);
        int axisIndex = -1;
        for (int i = 0; i < designAxisCount; i++)
        {
            if (R.U32(t, axes + (i * 8)) == tag)
            {
                axisIndex = i;
                break;
            }
        }
        if (axisIndex < 0)
        {
            return false;
        }
        int valueCount = R.U16(t, 12);
        int offsets = (int)R.U32(t, 14);
        for (int i = 0; i < valueCount; i++)
        {
            int o = R.U16(t, offsets + (i * 2));
            if (o != 0 && AxisValue(t, offsets + o, axisIndex, out value))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary><c>AxisValue::get_value</c>.</summary>
    private static bool AxisValue(ReadOnlySpan<byte> t, int v, int axisIndex, out float value)
    {
        value = 0;
        int format = R.U16(t, v);
        if (format is < 1 or > 4 || (R.U16(t, v + 4) & 1) != 0)
        {
            return false; // Unknown format, or OLDER_SIBLING_FONT_ATTRIBUTE.
        }
        if (format == 4)
        {
            for (int i = 0, n = R.U16(t, v + 2); i < n; i++)
            {
                int r = v + 8 + (i * 6);
                if (R.U16(t, r) == axisIndex)
                {
                    value = R.I32(t, r + 2) / 65536f;
                    return true;
                }
            }
            return false;
        }
        if (R.U16(t, v + 2) != axisIndex)
        {
            return false;
        }
        value = R.I32(t, v + 8) / 65536f;
        return true;
    }

    /// <summary><c>STAT::sanitize</c>.</summary>
    internal static bool SanitizeStat(ReadOnlySpan<byte> t)
    {
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 20) || R.U16(t, 0) != 1 || R.U16(t, 2) == 0)
        {
            return false;
        }
        int designAxisCount = R.U16(t, 6), valueCount = R.U16(t, 12);
        long axes = R.U32(t, 8), offsets = R.U32(t, 14);
        if (!c.CheckRange(axes, designAxisCount * 8L) || !c.CheckRange(offsets, valueCount * 2L))
        {
            return false;
        }
        for (int i = 0; i < valueCount; i++)
        {
            int o = R.U16(t, (int)offsets + (i * 2));
            if (o == 0)
            {
                continue;
            }
            long v = offsets + o;
            if (!c.CheckStruct(v, 2))
            {
                return false;
            }
            bool ok = R.U16(t, (int)v) switch
            {
                1 => c.CheckStruct(v, 12),
                2 => c.CheckStruct(v, 20),
                3 => c.CheckStruct(v, 16),
                4 => c.CheckStruct(v, 8) && c.CheckRange(v + 8, R.U16(t, (int)v + 2) * 6L),
                _ => true,
            };
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }
}
