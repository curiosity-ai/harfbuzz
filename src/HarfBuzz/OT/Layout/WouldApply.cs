// Port of hb_would_apply_context_t and the would_apply() of the GSUB subtables
// (hb_ot_layout_lookup_would_substitute_with_buffer).
namespace HarfBuzz.OT.Layout;

internal static class WouldApply
{
    private ref struct Ctx(ReadOnlySpan<byte> t, ReadOnlySpan<uint> glyphs, bool zeroContext, Buffer? buffer)
    {
        public readonly ReadOnlySpan<byte> T = t;
        public readonly ReadOnlySpan<uint> Glyphs = glyphs;
        public readonly bool ZeroContext = zeroContext;
        public readonly Buffer? Buffer = buffer;

        public readonly bool ChargeOps(int count)
        {
            if (Buffer is null)
            {
                return true;
            }
            if (Buffer.MaxOps < count)
            {
                Buffer.MaxOps = -1;
                Buffer.Successful = false;
                return false;
            }
            Buffer.MaxOps -= count;
            return true;
        }
    }

    private static int Off16(ReadOnlySpan<byte> t, int b, int at)
    {
        if (b == 0)
        {
            return 0;
        }
        int o = R.U16(t, b + at);
        return o == 0 ? 0 : b + o;
    }

    /// <summary><c>hb_ot_layout_lookup_would_substitute_with_buffer</c>.</summary>
    public static bool LookupWouldSubstitute(Face face, int lookupIndex, ReadOnlySpan<uint> glyphs, bool zeroContext, Buffer? buffer)
    {
        GsubGpos gsub = face.Ot.Gsub;
        if ((uint)lookupIndex >= (uint)gsub.LookupCount)
        {
            return false;
        }
        LookupInfo? l = gsub.GetLookup(lookupIndex);
        if (l is null || glyphs.Length == 0)
        {
            return false;
        }
        var c = new Ctx(gsub.Table, glyphs, zeroContext, buffer);
        if (!c.ChargeOps(1 + l.Subtables.Length))
        {
            return false;
        }
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            if (l.Subtables[i] != 0 && Subtable(ref c, l.SubtableTypes[i], l.Subtables[i]))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Covered(ref Ctx c, int sub) => Coverage.Get(c.T, Off16(c.T, sub, 2), c.Glyphs[0]) != Coverage.NotCovered;

    private static bool Subtable(ref Ctx c, int type, int sub)
    {
        ReadOnlySpan<byte> t = c.T;
        int format = R.U16(t, sub);
        switch (type)
        {
            case 1 or 2 or 3 or 8:
                return (type == 1 ? format is 1 or 2 : format == 1) && c.Glyphs.Length == 1 && Covered(ref c, sub);
            case 4:
            {
                if (format != 1)
                {
                    return false;
                }
                int index = Coverage.Get(t, Off16(t, sub, 2), c.Glyphs[0]);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int set = index < R.U16(t, sub + 4) ? Off16(t, sub, 6 + (index * 2)) : 0;
                int n = set == 0 ? 0 : R.U16(t, set);
                if (!c.ChargeOps(n))
                {
                    return false;
                }
                for (int i = 0; i < n; i++)
                {
                    int lig = Off16(t, set, 2 + (i * 2));
                    int compCount = R.U16(t, lig + 2);
                    if (c.Glyphs.Length != compCount)
                    {
                        continue;
                    }
                    bool ok = true;
                    for (int k = 1; k < c.Glyphs.Length; k++)
                    {
                        if (c.Glyphs[k] != R.U16(t, lig + 4 + ((k - 1) * 2)))
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (ok)
                    {
                        return true;
                    }
                }
                return false;
            }
            case 5:
                return Context(ref c, sub, format);
            case 6:
                return ChainContext(ref c, sub, format);
            default:
                return false;
        }
    }

    private static bool MatchInput(ref Ctx c, int count, int input, MatchKind kind, int data)
    {
        if (count != c.Glyphs.Length)
        {
            return false;
        }
        ReadOnlySpan<byte> t = c.T;
        for (int i = 1; i < count; i++)
        {
            uint value = R.U16(t, input + ((i - 1) * 2));
            uint g = c.Glyphs[i];
            bool m = kind switch
            {
                MatchKind.Glyph => g == value,
                MatchKind.Class => ClassDef.Get(t, data, g) == value,
                MatchKind.Coverage => Coverage.Get(t, value == 0 ? 0 : data + (int)value, g) != Coverage.NotCovered,
                _ => true,
            };
            if (!m)
            {
                return false;
            }
        }
        return true;
    }

    private static bool RuleSet(ref Ctx c, int ruleSet, MatchKind kind, int data, bool chain)
    {
        ReadOnlySpan<byte> t = c.T;
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        if (!c.ChargeOps(n))
        {
            return false;
        }
        for (int i = 0; i < n; i++)
        {
            int rule = Off16(t, ruleSet, 2 + (i * 2));
            if (rule == 0)
            {
                continue;
            }
            if (!chain)
            {
                if (MatchInput(ref c, R.U16(t, rule), rule + 4, kind, data))
                {
                    return true;
                }
            }
            else
            {
                int backtrackCount = R.U16(t, rule);
                int inputAt = rule + 2 + (backtrackCount * 2);
                int inputCount = R.U16(t, inputAt);
                int lookaheadAt = inputAt + 2 + (Math.Max(0, inputCount - 1) * 2);
                int lookaheadCount = R.U16(t, lookaheadAt);
                if ((!c.ZeroContext || (backtrackCount == 0 && lookaheadCount == 0)) &&
                    MatchInput(ref c, inputCount, inputAt + 2, kind, data))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool Context(ref Ctx c, int sub, int format)
    {
        ReadOnlySpan<byte> t = c.T;
        switch (format)
        {
            case 1:
            {
                int index = Coverage.Get(t, Off16(t, sub, 2), c.Glyphs[0]);
                int rs = (uint)index < R.U16(t, sub + 4) ? Off16(t, sub, 6 + (index * 2)) : 0;
                return RuleSet(ref c, rs, MatchKind.Glyph, 0, chain: false);
            }
            case 2:
            {
                int classDef = Off16(t, sub, 4);
                uint index = ClassDef.Get(t, classDef, c.Glyphs[0]);
                int rs = index < R.U16(t, sub + 6) ? Off16(t, sub, 8 + ((int)index * 2)) : 0;
                return RuleSet(ref c, rs, MatchKind.Class, classDef, chain: false);
            }
            case 3:
                return MatchInput(ref c, R.U16(t, sub + 2), sub + 8, MatchKind.Coverage, sub);
            default:
                return false;
        }
    }

    private static bool ChainContext(ref Ctx c, int sub, int format)
    {
        ReadOnlySpan<byte> t = c.T;
        switch (format)
        {
            case 1:
            {
                int index = Coverage.Get(t, Off16(t, sub, 2), c.Glyphs[0]);
                int rs = (uint)index < R.U16(t, sub + 4) ? Off16(t, sub, 6 + (index * 2)) : 0;
                return RuleSet(ref c, rs, MatchKind.Glyph, 0, chain: true);
            }
            case 2:
            {
                int inputClassDef = Off16(t, sub, 6);
                uint index = ClassDef.Get(t, inputClassDef, c.Glyphs[0]);
                int rs = index < R.U16(t, sub + 10) ? Off16(t, sub, 12 + ((int)index * 2)) : 0;
                return RuleSet(ref c, rs, MatchKind.Class, inputClassDef, chain: true);
            }
            case 3:
            {
                int backtrackCount = R.U16(t, sub + 2);
                int inputAt = sub + 4 + (backtrackCount * 2);
                int inputCount = R.U16(t, inputAt);
                int lookaheadAt = inputAt + 2 + (inputCount * 2);
                int lookaheadCount = R.U16(t, lookaheadAt);
                return (!c.ZeroContext || (backtrackCount == 0 && lookaheadCount == 0)) &&
                    MatchInput(ref c, inputCount, inputAt + 4, MatchKind.Coverage, sub);
            }
            default:
                return false;
        }
    }
}
