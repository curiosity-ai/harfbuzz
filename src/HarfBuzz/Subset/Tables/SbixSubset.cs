// Port of the subset() methods of OT/Color/sbix/sbix.hh.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal static class SbixSubset
{
    private static bool Sanitize(ReadOnlySpan<byte> t, uint numGlyphs)
    {
        if (t.Length < 8 || R.U16(t, 0) < 1) return false;
        uint n = R.U32(t, 4);
        if (!R.Has(t, 8, (long)n * 4)) return false;
        for (uint i = 0; i < n; i++)
        {
            uint off = R.U32(t, 8 + (int)(i * 4));
            if (off == 0) continue;
            if (!R.Has(t, (int)Math.Min(off, int.MaxValue), 4 + (((long)numGlyphs + 1) * 4))) return false;
        }
        return true;
    }

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!Sanitize(t, (uint)c.Plan.Source.GlyphCount)) return false;
        Serializer s = c.Serializer;
        if (s.Embed(t[..4]) < 0) return false;

        int arr = s.Head;
        if (s.AllocateSize(4) < 0) return false;
        uint len = 0;
        List<int> newStrikes = [];
        List<int> objidxs = [];
        int n = (int)R.U32(t, 4);
        for (int i = n - 1; i >= 0; i--)
        {
            len++;
            if (!s.ExtendSize(arr, 4 + (len * 4L))) return false;
            int o = arr + 4 + (int)((len - 1) * 4);
            s.PutU32(o, 0);
            s.PutU32(arr, len);
            Serializer.Snapshot snap = s.TakeSnapshot();
            s.Push();
            bool ret = AddStrike(c, t, i);
            if (!ret)
            {
                s.PopDiscard();
                len--;
                s.PutU32(arr, len);
                s.Revert(snap);
            }
            else
            {
                objidxs.Add(s.PopPack());
                newStrikes.Add(o);
            }
        }
        for (int i = 0; i < newStrikes.Count; i++)
            s.AddLink32(newStrikes[i], objidxs[newStrikes.Count - 1 - i]);
        return true;
    }

    private static bool AddStrike(SubsetContext c, ReadOnlySpan<byte> t, int i)
    {
        uint off = R.U32(t, 8 + (i * 4));
        if (off == 0 || (uint)c.Source.Length < off) return false;
        return StrikeSubset(c, t, (int)off, (uint)c.Source.Length - off);
    }

    private static bool StrikeSubset(SubsetContext c, ReadOnlySpan<byte> t, int strike, uint availableLen)
    {
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        uint numOutputGlyphs = plan.NumOutputGlyphs;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.Head;
        if (s.AllocateSize(4 + ((numOutputGlyphs + 1) * 4L)) < 0) return false;
        s.PutU16(outp, R.U16(t, strike));
        s.PutU16(outp + 2, R.U16(t, strike + 2));
        uint head = 4 + ((numOutputGlyphs + 1) * 4);
        bool hasGlyphs = false;
        for (uint newGid = 0; newGid < numOutputGlyphs; newGid++)
        {
            uint a = 0, b = 0;
            bool have = plan.OldGidForNewGid(newGid, out uint oldGid);
            if (have)
            {
                a = R.U32(t, strike + 4 + (int)(oldGid * 4));
                b = R.U32(t, strike + 4 + (int)((oldGid + 1) * 4));
            }
            if (!have || a == 0 || b == 0 || b <= a || b - a <= 8 || b > availableLen)
            {
                s.PutU32(outp + 4 + (int)(newGid * 4), head);
                continue;
            }
            hasGlyphs = true;
            uint delta = b - a;
            int g = strike + (int)a;
            int gp = s.AllocateSize(8, false);
            if (gp < 0) return false;
            t.Slice(g, 8).CopyTo(s.Span(gp, 8));
            if (s.Embed(R.Slice(t, g + 8, (int)(delta - 8))) < 0 && delta > 8) return false;
            s.PutU32(outp + 4 + (int)(newGid * 4), head);
            head += delta;
        }
        if (hasGlyphs) s.PutU32(outp + 4 + (int)(numOutputGlyphs * 4), head);
        else s.Revert(snap);
        return hasGlyphs;
    }
}
