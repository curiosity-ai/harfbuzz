// Port of hb-ot-shaper-hebrew.cc.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal sealed class HebrewShaper : OtShaper
{
    private static ReadOnlySpan<ushort> DageshForms =>
    [
        0xFB30, 0xFB31, 0xFB32, 0xFB33, 0xFB34, 0xFB35, 0xFB36, 0x0000, 0xFB38, 0xFB39, 0xFB3A, 0xFB3B, 0xFB3C, 0x0000, 0xFB3E,
        0x0000, 0xFB40, 0xFB41, 0x0000, 0xFB43, 0xFB44, 0x0000, 0xFB46, 0xFB47, 0xFB48, 0xFB49, 0xFB4A,
    ];

    public override bool HasCompose => true;

    public override bool Compose(NormalizeContext c, uint a, uint b, out uint ab)
    {
        bool found = UnicodeFuncs.Compose(a, b, out ab);
        if (found || c.Plan.HasGposMark)
        {
            return found;
        }
        switch (b)
        {
            case 0x05B4u:
                if (a == 0x05D9u)
                {
                    ab = 0xFB1Du;
                    found = true;
                }
                break;
            case 0x05B7u:
                if (a == 0x05F2u)
                {
                    ab = 0xFB1Fu;
                    found = true;
                }
                else if (a == 0x05D0u)
                {
                    ab = 0xFB2Eu;
                    found = true;
                }
                break;
            case 0x05B8u:
                if (a == 0x05D0u)
                {
                    ab = 0xFB2Fu;
                    found = true;
                }
                break;
            case 0x05B9u:
                if (a == 0x05D5u)
                {
                    ab = 0xFB4Bu;
                    found = true;
                }
                break;
            case 0x05BCu:
                if (a is >= 0x05D0u and <= 0x05EAu)
                {
                    ab = DageshForms[(int)(a - 0x05D0u)];
                    found = ab != 0;
                }
                else if (a == 0xFB2Au)
                {
                    ab = 0xFB2Cu;
                    found = true;
                }
                else if (a == 0xFB2Bu)
                {
                    ab = 0xFB2Du;
                    found = true;
                }
                break;
            case 0x05BFu:
                switch (a)
                {
                    case 0x05D1u:
                        ab = 0xFB4Cu;
                        found = true;
                        break;
                    case 0x05DBu:
                        ab = 0xFB4Du;
                        found = true;
                        break;
                    case 0x05E4u:
                        ab = 0xFB4Eu;
                        found = true;
                        break;
                }
                break;
            case 0x05C1u:
                if (a == 0x05E9u)
                {
                    ab = 0xFB2Au;
                    found = true;
                }
                else if (a == 0xFB49u)
                {
                    ab = 0xFB2Cu;
                    found = true;
                }
                break;
            case 0x05C2u:
                if (a == 0x05E9u)
                {
                    ab = 0xFB2Bu;
                    found = true;
                }
                else if (a == 0xFB49u)
                {
                    ab = 0xFB2Du;
                    found = true;
                }
                break;
        }
        return found;
    }

    public override bool HasReorderMarks => true;

    public override void ReorderMarks(ShapePlan plan, Buffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = start + 2; i < end; i++)
        {
            uint c0 = GlyphInfoProps.GetModifiedCombiningClass(info[i - 2]);
            uint c1 = GlyphInfoProps.GetModifiedCombiningClass(info[i - 1]);
            uint c2 = GlyphInfoProps.GetModifiedCombiningClass(info[i]);
            // patach or qamats; sheva or hiriq; meteg or below.
            if (c0 is 20 or 21 && c1 is 22 or 23 && c2 is 25 or CombiningClass.Below)
            {
                buffer.MergeClusters(i - 1, i + 1);
                (info[i - 1], info[i]) = (info[i], info[i - 1]);
                break;
            }
        }
    }

    public override uint GposTag => OtTags.T("hebr");

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefLate;
}
