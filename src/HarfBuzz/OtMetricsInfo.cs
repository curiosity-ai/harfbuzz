// Port of the public API of hb-ot-metrics.h / hb-ot-metrics.cc (font-wide metrics from OS/2, hhea,
// vhea and post, with MVAR variations).
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>Metric tags (<c>hb_ot_metrics_tag_t</c>), the MVAR value tags.</summary>
public enum MetricsTag : uint
{
    HorizontalAscender = 0x68617363, // 'hasc'
    HorizontalDescender = 0x68647363, // 'hdsc'
    HorizontalLineGap = 0x686C6770, // 'hlgp'
    HorizontalClippingAscent = 0x68636C61, // 'hcla'
    HorizontalClippingDescent = 0x68636C64, // 'hcld'
    VerticalAscender = 0x76617363, // 'vasc'
    VerticalDescender = 0x76647363, // 'vdsc'
    VerticalLineGap = 0x766C6770, // 'vlgp'
    HorizontalCaretRise = 0x68637273, // 'hcrs'
    HorizontalCaretRun = 0x6863726E, // 'hcrn'
    HorizontalCaretOffset = 0x68636F66, // 'hcof'
    VerticalCaretRise = 0x76637273, // 'vcrs'
    VerticalCaretRun = 0x7663726E, // 'vcrn'
    VerticalCaretOffset = 0x76636F66, // 'vcof'
    XHeight = 0x78686774, // 'xhgt'
    CapHeight = 0x63706874, // 'cpht'
    SubscriptEmXSize = 0x73627873, // 'sbxs'
    SubscriptEmYSize = 0x73627973, // 'sbys'
    SubscriptEmXOffset = 0x7362786F, // 'sbxo'
    SubscriptEmYOffset = 0x7362796F, // 'sbyo'
    SuperscriptEmXSize = 0x73707873, // 'spxs'
    SuperscriptEmYSize = 0x73707973, // 'spys'
    SuperscriptEmXOffset = 0x7370786F, // 'spxo'
    SuperscriptEmYOffset = 0x7370796F, // 'spyo'
    StrikeoutSize = 0x73747273, // 'strs'
    StrikeoutOffset = 0x7374726F, // 'stro'
    UnderlineSize = 0x756E6473, // 'unds'
    UnderlineOffset = 0x756E646F, // 'undo'
}

/// <summary>Font-wide metrics (<c>hb_ot_metrics_*</c>), in the font's scale.</summary>
public static class OtMetricsInfo
{
    // Private tags of hb-ot-metrics.cc (harfbuzz#1866): one table's value without the typo/hhea choice.
    internal const uint AscenderOs2 = 0x4F617363, AscenderHhea = 0x48617363, DescenderOs2 = 0x4F647363,
        DescenderHhea = 0x48647363, LineGapOs2 = 0x4F6C6770, LineGapHhea = 0x486C6770;

    private enum Axis : byte { X, Y }

    private static bool Os2HasData(ReadOnlySpan<byte> os2) =>
        os2.Length >= 78 && (R.U16(os2, 4) | R.U16(os2, 6) | R.U16(os2, 64) | R.U16(os2, 66)) != 0;

    private static bool Os2V2HasData(ReadOnlySpan<byte> os2) =>
        os2.Length >= 96 && R.U16(os2, 0) >= 2 && (R.U16(os2, 86) | R.U16(os2, 88)) != 0;

    private static ReadOnlySpan<byte> Hea(Face face, uint tag)
    {
        ReadOnlySpan<byte> t = face.Table(tag);
        return t.Length >= 36 && R.U16(t, 0) == 1 ? t : default;
    }

    private static ReadOnlySpan<byte> Post(Face face)
    {
        ReadOnlySpan<byte> t = face.Table(OtTags.Post);
        uint v = R.U32(t, 0);
        return t.Length >= 32 && (v == 0x00010000 || v == 0x00030000 || (v == 0x00020000 && t.Length >= 34 && R.Has(t, 34, (long)R.U16(t, 32) * 2))) ? t : default;
    }

    private static int Scale(Font font, Axis axis, float v) => axis == Axis.X ? font.EmScalefX(v) : font.EmScalefY(v);

    private static float Fix(float v, MetricsTag tag) => tag switch
    {
        MetricsTag.HorizontalAscender or MetricsTag.VerticalAscender => MathF.Abs(v),
        MetricsTag.HorizontalDescender or MetricsTag.VerticalDescender => -MathF.Abs(v),
        _ => v,
    };

    /// <summary><c>hb_ot_metrics_get_variation</c>: the MVAR delta for <paramref name="tag"/> in font units.</summary>
    public static float GetVariation(Font font, MetricsTag tag) => OT.Var.Mvar.GetVar(font, (uint)tag);

    /// <summary><c>hb_ot_metrics_get_x_variation</c>.</summary>
    public static int GetXVariation(Font font, MetricsTag tag) => font.EmScalefX(GetVariation(font, tag));

    /// <summary><c>hb_ot_metrics_get_y_variation</c>.</summary>
    public static int GetYVariation(Font font, MetricsTag tag) => font.EmScalefY(GetVariation(font, tag));

    /// <summary><c>hb_ot_metrics_get_position</c>: false when the font has no such metric.</summary>
    public static bool TryGetPosition(Font font, MetricsTag tag, out int position) => TryGetPosition(font, (uint)tag, out position);

    internal static bool TryGetPosition(Font font, uint tag, out int position)
    {
        position = 0;
        Face face = font.Face;
        ReadOnlySpan<byte> os2 = face.Ot.Os2;
        ReadOnlySpan<byte> hhea = Hea(face, OtTags.Hhea);
        ReadOnlySpan<byte> vhea = Hea(face, OtTags.Vhea);
        var mtag = (MetricsTag)tag;
        bool typo = os2.Length >= 64 && (R.U16(os2, 62) & (1 << 7)) != 0;
        // _hb_ot_metrics_get_position_common.
        bool Common(ReadOnlySpan<byte> table, bool has, int at, Axis axis, out int pos, Font font)
        {
            pos = 0;
            if (!has)
            {
                return false;
            }
            pos = Scale(font, axis, Fix(R.I16(table, at) + OT.Var.Mvar.GetVar(font, tag), mtag));
            return true;
        }
        bool Plain(ReadOnlySpan<byte> table, bool has, int at, Axis axis, bool unsigned, out int pos, Font font)
        {
            pos = 0;
            if (!has)
            {
                return false;
            }
            float v = unsigned ? R.U16(table, at) : R.I16(table, at);
            pos = Scale(font, axis, v + OT.Var.Mvar.GetVar(font, tag));
            return true;
        }
        switch (tag)
        {
            case (uint)MetricsTag.HorizontalAscender:
                return (typo && Common(os2, Os2HasData(os2), 68, Axis.Y, out position, font)) || Common(hhea, !hhea.IsEmpty, 4, Axis.Y, out position, font);
            case (uint)MetricsTag.HorizontalDescender:
                return (typo && Common(os2, Os2HasData(os2), 70, Axis.Y, out position, font)) || Common(hhea, !hhea.IsEmpty, 6, Axis.Y, out position, font);
            case (uint)MetricsTag.HorizontalLineGap:
                return (typo && Common(os2, Os2HasData(os2), 72, Axis.Y, out position, font)) || Common(hhea, !hhea.IsEmpty, 8, Axis.Y, out position, font);
            case (uint)MetricsTag.VerticalAscender:
                return Common(vhea, !vhea.IsEmpty, 4, Axis.X, out position, font);
            case (uint)MetricsTag.VerticalDescender:
                return Common(vhea, !vhea.IsEmpty, 6, Axis.X, out position, font);
            case (uint)MetricsTag.VerticalLineGap:
                return Common(vhea, !vhea.IsEmpty, 8, Axis.X, out position, font);
            case (uint)MetricsTag.HorizontalClippingAscent:
                return Plain(os2, Os2HasData(os2), 74, Axis.Y, true, out position, font);
            case (uint)MetricsTag.HorizontalClippingDescent:
                return Plain(os2, Os2HasData(os2), 76, Axis.Y, true, out position, font);
            case (uint)MetricsTag.HorizontalCaretRise or (uint)MetricsTag.HorizontalCaretRun:
            {
                uint mult = 1;
                if (font.SyntheticSlant != 0)
                {
                    uint rise = R.U16(hhea, 18);
                    uint upem = (uint)face.Upem;
                    mult = rise != 0 && rise < upem ? Math.Min(upem / rise, 256u) : 1u;
                }
                if (tag == (uint)MetricsTag.HorizontalCaretRise)
                {
                    bool r = Plain(hhea, !hhea.IsEmpty, 18, Axis.Y, false, out position, font);
                    position = ClampToInt((long)position * mult);
                    return r;
                }
                int riseValue = 0;
                if (font.SyntheticSlant != 0 && Plain(hhea, !hhea.IsEmpty, 18, Axis.Y, false, out int rp, font))
                {
                    riseValue = rp;
                }
                bool ret = Plain(hhea, !hhea.IsEmpty, 20, Axis.X, false, out position, font);
                position = ClampToInt((long)position * mult);
                if (font.SyntheticSlant != 0)
                {
                    position = OT.Layout.BaseTable.SaturateAdd(position, ClampToInt((long)MathF.Round(mult * font.SlantXY * riseValue, MidpointRounding.AwayFromZero)));
                }
                return ret;
            }
            case (uint)MetricsTag.HorizontalCaretOffset:
                return Plain(hhea, !hhea.IsEmpty, 22, Axis.X, false, out position, font);
            case (uint)MetricsTag.VerticalCaretRise:
                return Plain(vhea, !vhea.IsEmpty, 18, Axis.X, false, out position, font);
            case (uint)MetricsTag.VerticalCaretRun:
                return Plain(vhea, !vhea.IsEmpty, 20, Axis.Y, false, out position, font);
            case (uint)MetricsTag.VerticalCaretOffset:
                return Plain(vhea, !vhea.IsEmpty, 22, Axis.Y, false, out position, font);
            case (uint)MetricsTag.XHeight:
                return Plain(os2, Os2V2HasData(os2), 86, Axis.Y, false, out position, font);
            case (uint)MetricsTag.CapHeight:
                return Plain(os2, Os2V2HasData(os2), 88, Axis.Y, false, out position, font);
            case (uint)MetricsTag.SubscriptEmXSize:
                return Plain(os2, Os2HasData(os2), 10, Axis.X, false, out position, font);
            case (uint)MetricsTag.SubscriptEmYSize:
                return Plain(os2, Os2HasData(os2), 12, Axis.Y, false, out position, font);
            case (uint)MetricsTag.SubscriptEmXOffset:
                return Plain(os2, Os2HasData(os2), 14, Axis.X, false, out position, font);
            case (uint)MetricsTag.SubscriptEmYOffset:
                return Plain(os2, Os2HasData(os2), 16, Axis.Y, false, out position, font);
            case (uint)MetricsTag.SuperscriptEmXSize:
                return Plain(os2, Os2HasData(os2), 18, Axis.X, false, out position, font);
            case (uint)MetricsTag.SuperscriptEmYSize:
                return Plain(os2, Os2HasData(os2), 20, Axis.Y, false, out position, font);
            case (uint)MetricsTag.SuperscriptEmXOffset:
                return Plain(os2, Os2HasData(os2), 22, Axis.X, false, out position, font);
            case (uint)MetricsTag.SuperscriptEmYOffset:
                return Plain(os2, Os2HasData(os2), 24, Axis.Y, false, out position, font);
            case (uint)MetricsTag.StrikeoutSize:
                return Plain(os2, Os2HasData(os2), 26, Axis.Y, false, out position, font);
            case (uint)MetricsTag.StrikeoutOffset:
                return Plain(os2, Os2HasData(os2), 28, Axis.Y, false, out position, font);
            case (uint)MetricsTag.UnderlineSize:
            {
                ReadOnlySpan<byte> post = Post(face);
                return Plain(post, !post.IsEmpty, 10, Axis.Y, false, out position, font);
            }
            case (uint)MetricsTag.UnderlineOffset:
            {
                ReadOnlySpan<byte> post = Post(face);
                return Plain(post, !post.IsEmpty, 8, Axis.Y, false, out position, font);
            }
            case AscenderOs2:
                return Plain(os2, Os2HasData(os2), 68, Axis.Y, false, out position, font);
            case AscenderHhea:
                return Plain(hhea, !hhea.IsEmpty, 4, Axis.Y, false, out position, font);
            case DescenderOs2:
                return Plain(os2, Os2HasData(os2), 70, Axis.Y, false, out position, font);
            case DescenderHhea:
                return Plain(hhea, !hhea.IsEmpty, 6, Axis.Y, false, out position, font);
            case LineGapOs2:
                return Plain(os2, Os2HasData(os2), 72, Axis.Y, false, out position, font);
            case LineGapHhea:
                return Plain(hhea, !hhea.IsEmpty, 8, Axis.Y, false, out position, font);
            default:
                return false;
        }
    }

    private static int ClampToInt(long v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    /// <summary><c>hb_ot_metrics_get_position_with_fallback</c>: the metric, else one synthesized from the font.</summary>
    public static int GetPositionWithFallback(Font font, MetricsTag tag)
    {
        TryGetPositionWithFallback(font, tag, out int position);
        return position;
    }

    internal static bool TryGetPositionWithFallback(Font font, MetricsTag tag, out int position)
    {
        if (TryGetPosition(font, tag, out position) &&
            ((tag != MetricsTag.StrikeoutSize && tag != MetricsTag.UnderlineSize) || position != 0))
        {
            return true;
        }
        (int xScale, int yScale) = font.Scale;
        switch (tag)
        {
            case MetricsTag.HorizontalAscender or MetricsTag.HorizontalClippingAscent:
                position = font.GetExtentsForDirection(Direction.LeftToRight).Ascender;
                break;
            case MetricsTag.VerticalAscender:
                position = font.GetExtentsForDirection(Direction.TopToBottom).Ascender;
                break;
            case MetricsTag.HorizontalDescender or MetricsTag.HorizontalClippingDescent:
                position = font.GetExtentsForDirection(Direction.LeftToRight).Descender;
                break;
            case MetricsTag.VerticalDescender:
                position = font.GetExtentsForDirection(Direction.TopToBottom).Descender;
                break;
            case MetricsTag.HorizontalLineGap:
                position = font.GetExtentsForDirection(Direction.LeftToRight).LineGap;
                break;
            case MetricsTag.VerticalLineGap:
                position = font.GetExtentsForDirection(Direction.TopToBottom).LineGap;
                break;
            case MetricsTag.HorizontalCaretRise or MetricsTag.VerticalCaretRise:
                position = 1;
                break;
            case MetricsTag.HorizontalCaretRun or MetricsTag.VerticalCaretRun or MetricsTag.HorizontalCaretOffset or MetricsTag.VerticalCaretOffset:
                position = 0;
                break;
            case MetricsTag.XHeight:
                position = font.TryGetNominalGlyph('x', out uint gx) && font.TryGetGlyphExtents(gx, out GlyphExtents ex) ? ex.YBearing : yScale / 2;
                break;
            case MetricsTag.CapHeight:
                position = font.TryGetNominalGlyph('O', out uint go) && font.TryGetGlyphExtents(go, out GlyphExtents eo)
                    ? ClampToInt(eo.Height + (2L * eo.YBearing))
                    : ClampToInt((long)yScale * 2 / 3);
                break;
            case MetricsTag.StrikeoutSize or MetricsTag.UnderlineSize:
                position = yScale / 18;
                break;
            case MetricsTag.StrikeoutOffset:
                position = GetPositionWithFallback(font, MetricsTag.HorizontalAscender) / 2;
                break;
            case MetricsTag.UnderlineOffset:
                position = (yScale == int.MinValue ? int.MaxValue : -yScale) / 18;
                break;
            case MetricsTag.SubscriptEmXSize or MetricsTag.SuperscriptEmXSize:
                position = ClampToInt((long)xScale * 10 / 12);
                break;
            case MetricsTag.SubscriptEmYSize or MetricsTag.SuperscriptEmYSize:
                position = ClampToInt((long)yScale * 10 / 12);
                break;
            case MetricsTag.SubscriptEmXOffset or MetricsTag.SuperscriptEmXOffset:
                position = 0;
                break;
            case MetricsTag.SubscriptEmYOffset or MetricsTag.SuperscriptEmYOffset:
                position = yScale / 5;
                break;
            default:
                position = 0;
                break;
        }
        return false;
    }
}
