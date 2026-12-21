// Port of SinglePosFormat1/2::position_single and ValueFormat::position_single (OT/Layout/GPOS),
// behind hb_ot_layout_lookup_get_optical_bound.
namespace HarfBuzz.OT.Layout;

internal sealed partial class ApplyContext
{
    /// <summary><c>position_single</c> of a SinglePos subtable: applies its value record for <paramref name="glyph"/>.</summary>
    public bool PositionSingle(int sub, uint glyph, ref GlyphPosition pos) => R.U16(T, sub) switch
    {
        1 => PositionSingle<SmallTypes>(sub, glyph, ref pos, format2: false),
        2 => PositionSingle<SmallTypes>(sub, glyph, ref pos, format2: true),
        3 => PositionSingle<MediumTypes>(sub, glyph, ref pos, format2: false),
        4 => PositionSingle<MediumTypes>(sub, glyph, ref pos, format2: true),
        _ => false,
    };

    private bool PositionSingle<TT>(int sub, uint glyph, ref GlyphPosition pos, bool format2)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), glyph);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int formatAt = sub + 2 + TT.LSize;
        uint valueFormat = R.U16(t, formatAt);
        if (!format2)
        {
            ApplyValue(valueFormat, sub, formatAt + 2, ref pos);
            return true;
        }
        if (index >= TT.U(t, formatAt + 2))
        {
            return false;
        }
        ApplyValue(valueFormat, sub, formatAt + 2 + TT.Size + (index * ValueLen(valueFormat) * 2), ref pos);
        return true;
    }
}
