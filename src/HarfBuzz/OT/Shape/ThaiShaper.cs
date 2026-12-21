// Port of hb-ot-shaper-thai.cc.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal sealed class ThaiShaper : OtShaper
{
    private const int NC = 0, AC = 1, RC = 2, DC = 3, NotConsonant = 4;
    private const int AV = 0, BV = 1, T = 2, NotMark = 3;
    private const int Nop = 0, SD = 1, SL = 2, SDL = 3, RD = 4;
    private const int T0 = 0, T1 = 1, T2 = 2, T3 = 3;
    private const int B0 = 0, B1 = 1, B2 = 2;

    private static int GetConsonantType(uint u)
    {
        if (u is 0x0E1Bu or 0x0E1Du or 0x0E1Fu)
        {
            return AC;
        }
        if (u is 0x0E0Du or 0x0E10u)
        {
            return RC;
        }
        if (u is 0x0E0Eu or 0x0E0Fu)
        {
            return DC;
        }
        return u is >= 0x0E01u and <= 0x0E2Eu ? NC : NotConsonant;
    }

    private static int GetMarkType(uint u)
    {
        if (u == 0x0E31u || u is >= 0x0E34u and <= 0x0E37u || u == 0x0E47u || u is >= 0x0E4Du and <= 0x0E4Eu)
        {
            return AV;
        }
        if (u is >= 0x0E38u and <= 0x0E3Au)
        {
            return BV;
        }
        return u is >= 0x0E48u and <= 0x0E4Cu ? T : NotMark;
    }

    private static ReadOnlySpan<ushort> SdMappings =>
    [
        0x0E48, 0xF70A, 0xF88B, 0x0E49, 0xF70B, 0xF88E, 0x0E4A, 0xF70C, 0xF891, 0x0E4B, 0xF70D, 0xF894, 0x0E4C, 0xF70E, 0xF897,
        0x0E38, 0xF718, 0xF89B, 0x0E39, 0xF719, 0xF89C, 0x0E3A, 0xF71A, 0xF89D,
    ];

    private static ReadOnlySpan<ushort> SdlMappings =>
    [
        0x0E48, 0xF705, 0xF88C, 0x0E49, 0xF706, 0xF88F, 0x0E4A, 0xF707, 0xF892, 0x0E4B, 0xF708, 0xF895, 0x0E4C, 0xF709, 0xF898,
    ];

    private static ReadOnlySpan<ushort> SlMappings =>
    [
        0x0E48, 0xF713, 0xF88A, 0x0E49, 0xF714, 0xF88D, 0x0E4A, 0xF715, 0xF890, 0x0E4B, 0xF716, 0xF893, 0x0E4C, 0xF717, 0xF896,
        0x0E31, 0xF710, 0xF884, 0x0E34, 0xF701, 0xF885, 0x0E35, 0xF702, 0xF886, 0x0E36, 0xF703, 0xF887, 0x0E37, 0xF704, 0xF888,
        0x0E47, 0xF712, 0xF889, 0x0E4D, 0xF711, 0xF899,
    ];

    private static ReadOnlySpan<ushort> RdMappings => [0x0E0D, 0xF70F, 0xF89A, 0x0E10, 0xF700, 0xF89E];

    private static uint PuaShape(uint u, int action, Font font)
    {
        ReadOnlySpan<ushort> mappings = action switch
        {
            SD => SdMappings,
            SDL => SdlMappings,
            SL => SlMappings,
            RD => RdMappings,
            _ => default,
        };
        if (action == Nop)
        {
            return u;
        }
        for (int i = 0; i < mappings.Length; i += 3)
        {
            if (mappings[i] == u)
            {
                if (font.TryGetNominalGlyph(mappings[i + 1], out _))
                {
                    return mappings[i + 1];
                }
                if (font.TryGetNominalGlyph(mappings[i + 2], out _))
                {
                    return mappings[i + 2];
                }
                break;
            }
        }
        return u;
    }

    private static ReadOnlySpan<byte> AboveStartState => [T0, T1, T0, T0, T3];

    // [state][mark] → (action, next)
    private static ReadOnlySpan<byte> AboveMachine =>
    [
        Nop, T3, Nop, T0, SD, T3,
        SL, T2, Nop, T1, SDL, T2,
        Nop, T3, Nop, T2, SL, T3,
        Nop, T3, Nop, T3, Nop, T3,
    ];

    private static ReadOnlySpan<byte> BelowStartState => [B0, B0, B1, B2, B2];

    private static ReadOnlySpan<byte> BelowMachine =>
    [
        Nop, B0, Nop, B2, Nop, B0,
        Nop, B1, RD, B2, Nop, B1,
        Nop, B2, SD, B2, Nop, B2,
    ];

    private static void DoThaiPuaShaping(Buffer buffer, Font font)
    {
        int aboveState = AboveStartState[NotConsonant];
        int belowState = BelowStartState[NotConsonant];
        int @base = 0;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            int mt = GetMarkType(info[i].Codepoint);
            if (mt == NotMark)
            {
                int ct = GetConsonantType(info[i].Codepoint);
                aboveState = AboveStartState[ct];
                belowState = BelowStartState[ct];
                @base = i;
                continue;
            }
            int aboveAction = AboveMachine[(aboveState * 6) + (mt * 2)];
            int belowAction = BelowMachine[(belowState * 6) + (mt * 2)];
            aboveState = AboveMachine[(aboveState * 6) + (mt * 2) + 1];
            belowState = BelowMachine[(belowState * 6) + (mt * 2) + 1];
            int action = aboveAction != Nop ? aboveAction : belowAction;
            buffer.UnsafeToBreak(@base, i);
            if (action == RD)
            {
                info[@base].Codepoint = PuaShape(info[@base].Codepoint, action, font);
            }
            else
            {
                info[i].Codepoint = PuaShape(info[i].Codepoint, action, font);
            }
        }
    }

    private static bool IsSaraAm(uint x) => (x & ~0x0080u) == 0x0E33u;

    private static bool IsAboveBaseMark(uint x)
    {
        uint u = x & ~0x0080u;
        return u is (>= 0x0E34u and <= 0x0E37u) or (>= 0x0E47u and <= 0x0E4Eu) or 0x0E31u or 0x0E3Bu;
    }

    public override bool HasPreprocessText => true;

    public override void PreprocessText(ShapePlan plan, Buffer buffer, Font font)
    {
        buffer.ClearOutput();
        int count = buffer.Len;
        for (buffer.Idx = 0; buffer.Idx < count;)
        {
            uint u = buffer.Cur().Codepoint;
            if (!IsSaraAm(u))
            {
                if (!buffer.NextGlyph())
                {
                    break;
                }
                continue;
            }
            buffer.OutputGlyph(u - 0x0E33u + 0x0E4Du);
            GlyphInfoProps.SetContinuation(ref buffer.Prev(), buffer);
            if (!buffer.ReplaceGlyph(u - 1))
            {
                break;
            }
            int end = buffer.OutLen;
            GlyphInfoProps.SetGeneralCategory(ref buffer.OutInfo[end - 2], Unicode.GeneralCategory.NonSpacingMark);
            int start = end - 2;
            while (start > 0 && IsAboveBaseMark(buffer.OutInfo[start - 1].Codepoint))
            {
                start--;
            }
            if (start + 2 < end)
            {
                buffer.MergeOutClusters(start, end);
                GlyphInfo t = buffer.OutInfo[end - 2];
                Array.Copy(buffer.OutInfo, start, buffer.OutInfo, start + 1, end - start - 2);
                buffer.OutInfo[start] = t;
            }
            if (start != 0)
            {
                buffer.MergeOutGraphemeClusters(start - 1, end);
            }
        }
        buffer.Sync();
        if (plan.Props.Script == Script.Thai && !plan.Map.FoundScript[0])
        {
            DoThaiPuaShaping(buffer, font);
        }
    }

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefLate;

    public override bool FallbackPosition => false;
}
