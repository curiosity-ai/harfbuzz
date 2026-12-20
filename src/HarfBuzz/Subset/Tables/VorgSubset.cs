// Port of VORG::subset (hb-ot-vorg-table.hh), versions 1 (16-bit glyphs) and 2 (24-bit).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal static class VorgSubset
{
    public static bool Subset(SubsetContext c)
    {
        byte[] t = c.SourceArray;
        if (t.Length < 4) return false;
        int major = R.U16(t, 0);
        if (major is not (1 or 2)) return false;
        int gs = major == 1 ? 2 : 3;
        if (t.Length < 6 + gs) return false;
        uint count = gs == 2 ? R.U16(t, 6) : R.U24(t, 6);
        int rec = 6 + gs, recSize = gs + 2;
        if (rec + ((long)count * recSize) > t.Length) return false;

        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6 + gs);
        if (outp < 0) return false;
        s.PutU16(outp, (uint)major);
        s.PutU16(outp + 2, 0);
        s.PutU16(outp + 4, R.U16(t, 4));
        uint n = 0;
        for (uint i = 0; i < count; i++)
        {
            int r = rec + ((int)i * recSize);
            uint glyph = gs == 2 ? R.U16(t, r) : R.U24(t, r);
            if (!c.Plan.Glyphset.Has(glyph)) continue;
            if (!c.Plan.NewGidForOldGid(glyph, out uint newGlyph)) newGlyph = 0xFFFFFFFF;
            int o = s.AllocateSize(recSize);
            if (o < 0) return true;
            if (gs == 2) s.PutU16(o, newGlyph);
            else s.PutU24(o, newGlyph);
            s.PutU16(o + gs, R.U16(t, r + gs));
            n++;
        }
        if (gs == 2) s.PutU16(outp + 6, n);
        else s.PutU24(outp + 6, n);
        return true;
    }
}
