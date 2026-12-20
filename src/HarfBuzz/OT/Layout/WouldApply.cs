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

    /// <summary>An offset of <paramref name="size"/> bytes (2, 3 or 4) from <paramref name="b"/>; 0 when null (or the base is).</summary>
    private static int Off(ReadOnlySpan<byte> t, int b, int at, int size = 2)
    {
        if (b == 0)
        {
            return 0;
        }
        uint o = size switch { 2 => R.U16(t, b + at), 3 => R.U24(t, b + at), _ => R.U32(t, b + at) };
        return o == 0 ? 0 : (int)Math.Min(b + (long)o, int.MaxValue);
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

    private static bool Covered(ref Ctx c, int sub, int l) => Coverage.Get(c.T, Off(c.T, sub, 2, l), c.Glyphs[0]) != Coverage.NotCovered;

    private static bool Subtable(ref Ctx c, int type, int sub)
    {
        ReadOnlySpan<byte> t = c.T;
        // w: Types::size (glyph ids, Types::HBUINT, Types::Offset); l: Types::LOffset (beyond-64k formats: 3 and 4).
        int format = GsubGpos.SubtableFormat(gsub: true, t, sub, type, out bool medium);
        int w = medium ? 3 : 2, l = medium ? 4 : 2;
        switch (type)
        {
            case 1 or 2 or 3 or 8:
                return (type == 1 ? format is 1 or 2 : format == 1) && c.Glyphs.Length == 1 && Covered(ref c, sub, l);
            case 4:
            {
                if (format != 1)
                {
                    return false;
                }
                int index = Coverage.Get(t, Off(t, sub, 2, l), c.Glyphs[0]);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int set = index < LT.Value(t, sub + 2 + l, w) ? Off(t, sub, 2 + l + w + (index * w), w) : 0;
                int n = set == 0 ? 0 : R.U16(t, set);
                if (!c.ChargeOps(n))
                {
                    return false;
                }
                for (int i = 0; i < n; i++)
                {
                    int lig = Off(t, set, 2 + (i * w), w);
                    int compCount = R.U16(t, lig + w);
                    if (c.Glyphs.Length != compCount)
                    {
                        continue;
                    }
                    bool ok = true;
                    for (int k = 1; k < c.Glyphs.Length; k++)
                    {
                        if (c.Glyphs[k] != LT.Value(t, lig + w + 2 + ((k - 1) * w), w))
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
                return Context(ref c, sub, format, w, l);
            case 6:
                return ChainContext(ref c, sub, format, w, l);
            default:
                return false;
        }
    }

    /// <summary><paramref name="input"/>: count-1 values of <paramref name="v"/> bytes.</summary>
    private static bool MatchInput(ref Ctx c, int count, int input, int v, MatchKind kind, int data)
    {
        if (count != c.Glyphs.Length)
        {
            return false;
        }
        ReadOnlySpan<byte> t = c.T;
        for (int i = 1; i < count; i++)
        {
            uint value = LT.Value(t, input + ((i - 1) * v), v);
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

    /// <summary>A (chain) rule set with <paramref name="o"/>-byte rule offsets and <paramref name="v"/>-byte rule values.</summary>
    private static bool RuleSet(ref Ctx c, int ruleSet, int o, int v, MatchKind kind, int data, bool chain)
    {
        ReadOnlySpan<byte> t = c.T;
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        if (!c.ChargeOps(n))
        {
            return false;
        }
        for (int i = 0; i < n; i++)
        {
            int rule = Off(t, ruleSet, 2 + (i * o), o);
            if (rule == 0)
            {
                continue;
            }
            if (!chain)
            {
                if (MatchInput(ref c, R.U16(t, rule), rule + 4, v, kind, data))
                {
                    return true;
                }
            }
            else
            {
                int backtrackCount = R.U16(t, rule);
                int inputAt = rule + 2 + (backtrackCount * v);
                int inputCount = R.U16(t, inputAt);
                int lookaheadAt = inputAt + 2 + (Math.Max(0, inputCount - 1) * v);
                int lookaheadCount = R.U16(t, lookaheadAt);
                if ((!c.ZeroContext || (backtrackCount == 0 && lookaheadCount == 0)) &&
                    MatchInput(ref c, inputCount, inputAt + 2, v, kind, data))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool Context(ref Ctx c, int sub, int format, int w, int l)
    {
        ReadOnlySpan<byte> t = c.T;
        switch (format)
        {
            case 1:
            {
                // RuleSet<Types>: 16-bit rule offsets, Types::HBUINT glyphs.
                int index = Coverage.Get(t, Off(t, sub, 2, l), c.Glyphs[0]);
                int rs = (uint)index < LT.Value(t, sub + 2 + l, w) ? Off(t, sub, 2 + l + w + (index * w), w) : 0;
                return RuleSet(ref c, rs, 2, w, MatchKind.Glyph, 0, chain: false);
            }
            case 2:
            {
                // ClassRuleSet<Types>: Types::Offset rule offsets, 16-bit classes.
                int classDef = Off(t, sub, 2 + l, l);
                uint index = ClassDef.Get(t, classDef, c.Glyphs[0]);
                int rs = index < LT.Value(t, sub + 2 + (2 * l), w) ? Off(t, sub, 2 + (2 * l) + w + ((int)index * w), w) : 0;
                return RuleSet(ref c, rs, w, 2, MatchKind.Class, classDef, chain: false);
            }
            case 3:
                return MatchInput(ref c, R.U16(t, sub + 2), sub + 6 + w, w, MatchKind.Coverage, sub);
            default:
                return false;
        }
    }

    private static bool ChainContext(ref Ctx c, int sub, int format, int w, int l)
    {
        ReadOnlySpan<byte> t = c.T;
        switch (format)
        {
            case 1:
            {
                // ChainRuleSet<Types>: Types::Offset rule offsets, Types::HBUINT glyphs.
                int index = Coverage.Get(t, Off(t, sub, 2, l), c.Glyphs[0]);
                int rs = (uint)index < LT.Value(t, sub + 2 + l, w) ? Off(t, sub, 2 + l + w + (index * w), w) : 0;
                return RuleSet(ref c, rs, w, w, MatchKind.Glyph, 0, chain: true);
            }
            case 2:
            {
                // ChainClassRuleSet<Types>: an Array16Of of Types::Offset rule set offsets, 16-bit classes.
                int inputClassDef = Off(t, sub, 2 + (2 * l), l);
                uint index = ClassDef.Get(t, inputClassDef, c.Glyphs[0]);
                int countAt = 2 + (4 * l);
                int rs = index < R.U16(t, sub + countAt) ? Off(t, sub, countAt + 2 + ((int)index * w), w) : 0;
                return RuleSet(ref c, rs, w, 2, MatchKind.Class, inputClassDef, chain: true);
            }
            case 3:
            {
                int backtrackCount = R.U16(t, sub + 2);
                int inputAt = sub + 4 + (backtrackCount * 2);
                int inputCount = R.U16(t, inputAt);
                int lookaheadAt = inputAt + 2 + (inputCount * 2);
                int lookaheadCount = R.U16(t, lookaheadAt);
                return (!c.ZeroContext || (backtrackCount == 0 && lookaheadCount == 0)) &&
                    MatchInput(ref c, inputCount, inputAt + 4, 2, MatchKind.Coverage, sub);
            }
            default:
                return false;
        }
    }
}
