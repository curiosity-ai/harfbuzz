// Port of SinglePosFormat1/2::position_single and ValueFormat::position_single (OT/Layout/GPOS),
// behind hb_ot_layout_lookup_get_optical_bound.
namespace HarfBuzz.OT.Layout;

internal sealed partial class ApplyContext
{
    /// <summary><c>position_single</c> of a SinglePos subtable: applies its value record for <paramref name="glyph"/>.</summary>
    public bool PositionSingle(int sub, uint glyph, ref GlyphPosition pos)
    {
        ReadOnlySpan<byte> t = T;
        int format = R.U16(t, sub);
        int cov = R.U16(t, sub + 2) == 0 ? 0 : sub + R.U16(t, sub + 2);
        int index = Coverage.Get(t, cov, glyph);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        uint valueFormat = R.U16(t, sub + 4);
        switch (format)
        {
            case 1:
                ApplyValue(valueFormat, sub, sub + 6, ref pos);
                return true;
            case 2:
                if (index >= R.U16(t, sub + 6))
                {
                    return false;
                }
                ApplyValue(valueFormat, sub, sub + 8 + (index * ValueLen(valueFormat) * 2), ref pos);
                return true;
            default:
                return false;
        }
    }
}
