// Port of hb-ot-metrics.cc (_hb_ot_metrics_get_position_common) for the font extents.
namespace HarfBuzz.OT;

internal static class OtMetrics
{
    private static readonly uint Hasc = OtTags.T("hasc"), Hdsc = OtTags.T("hdsc"), Hlgp = OtTags.T("hlgp"),
        Vasc = OtTags.T("vasc"), Vdsc = OtTags.T("vdsc"), Vlgp = OtTags.T("vlgp");

    public static bool TryGetHExtents(Font font, out FontExtents e)
    {
        e = default;
        Face face = font.Face;
        ReadOnlySpan<byte> os2 = face.Ot.Os2;
        ReadOnlySpan<byte> hhea = face.Table(OtTags.Hhea);
        bool hasHhea = hhea.Length >= 36 && R.U16(hhea, 0) == 1;
        // use_typo_metrics () && OS2::has_data (): a weight, width or first/last character index.
        bool typo = os2.Length >= 78 && (R.U16(os2, 62) & (1 << 7)) != 0 &&
            (R.U16(os2, 4) | R.U16(os2, 6) | R.U16(os2, 64) | R.U16(os2, 66)) != 0;
        if (typo)
        {
            e.Ascender = font.EmScalefY(MathF.Abs(R.I16(os2, 68) + Var.Mvar.GetVar(font, Hasc)));
            e.Descender = font.EmScalefY(-MathF.Abs(R.I16(os2, 70) + Var.Mvar.GetVar(font, Hdsc)));
            e.LineGap = font.EmScalefY(R.I16(os2, 72) + Var.Mvar.GetVar(font, Hlgp));
            return true;
        }
        if (!hasHhea)
        {
            return false;
        }
        e.Ascender = font.EmScalefY(MathF.Abs(R.I16(hhea, 4) + Var.Mvar.GetVar(font, Hasc)));
        e.Descender = font.EmScalefY(-MathF.Abs(R.I16(hhea, 6) + Var.Mvar.GetVar(font, Hdsc)));
        e.LineGap = font.EmScalefY(R.I16(hhea, 8) + Var.Mvar.GetVar(font, Hlgp));
        return true;
    }

    public static bool TryGetVExtents(Font font, out FontExtents e)
    {
        e = default;
        ReadOnlySpan<byte> vhea = font.Face.Table(OtTags.Vhea);
        if (vhea.Length < 36 || R.U16(vhea, 0) != 1)
        {
            return false;
        }
        e.Ascender = font.EmScalefX(MathF.Abs(R.I16(vhea, 4) + Var.Mvar.GetVar(font, Vasc)));
        e.Descender = font.EmScalefX(-MathF.Abs(R.I16(vhea, 6) + Var.Mvar.GetVar(font, Vdsc)));
        e.LineGap = font.EmScalefX(R.I16(vhea, 8) + Var.Mvar.GetVar(font, Vlgp));
        return true;
    }
}
